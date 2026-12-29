using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using OutWit.Shared.Intelligence.Mcp.Model;
using OutWit.Shared.Intelligence.Tools.Interfaces;
using OutWit.Shared.Intelligence.Tools.Model;

namespace OutWit.Shared.Intelligence.Mcp
{
    /// <summary>
    /// One client's session: its listings, its calls, and word of a list that changed.
    /// </summary>
    internal sealed class IntelligenceMcpSession
    {
        #region Fields

        private readonly IIntelligenceToolRegistry m_registry;

        private readonly IntelligenceMcpServerOptions m_options;

        private readonly IntelligenceMcpCalls m_calls;

        private readonly IntelligenceMcpChanges m_changes;

        private readonly ILoggerFactory m_loggers;

        private readonly ILogger m_logger;

        private readonly string m_id = Guid.NewGuid().ToString("N");

        #endregion

        #region Constructors

        public IntelligenceMcpSession(IIntelligenceToolRegistry registry, IIntelligenceToolDispatcher dispatcher, IntelligenceMcpServerOptions options, ILoggerFactory loggers)
        {
            m_registry = registry;
            m_options = options;
            m_loggers = loggers;
            m_logger = loggers.CreateLogger<IntelligenceMcpServer>();
            m_calls = new IntelligenceMcpCalls(dispatcher, options, m_logger);
            m_changes = new IntelligenceMcpChanges(registry);
        }

        #endregion

        #region Functions

        /// <summary>
        /// Serves the client until it leaves or the token is cancelled.
        /// </summary>
        /// <param name="transport">The client's transport.</param>
        /// <param name="cancellationToken">Ends the session.</param>
        /// <returns>A task that ends with the session, without an exception when the token was cancelled.</returns>
        public async Task RunAsync(ITransport transport, CancellationToken cancellationToken)
        {
            using var session = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            using var served = new CancellationTokenSource();
            var client = new IntelligenceMcpTransport(transport, m_options.Grace, m_logger);
            var leaving = LeaveAsync(client.CarryAsync(served.Token), session);
            var changes = m_changes.TellAsync(served.Token);
            try
            {
                var handlers = new McpServerHandlers { ListToolsHandler = ListAsync, CallToolHandler = CallAsync };
                await using var server = McpServer.Create(client, Protocol(m_options, handlers, m_changes.Signal), m_loggers);
                await server.RunAsync(session.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (session.IsCancellationRequested)
            {
                // The client left in the middle of a call, or the host ends the session.
            }
            finally
            {
                await served.CancelAsync().ConfigureAwait(false);
                await leaving.ConfigureAwait(false);
                await changes.ConfigureAwait(false);
            }
        }

        /// <summary>
        /// A server as the protocol's own has it.
        /// </summary>
        /// <param name="options">Who the server is.</param>
        /// <param name="handlers">Its listing and its calls.</param>
        /// <param name="signal">Says that the list changed.</param>
        /// <returns>The options.</returns>
        public static McpServerOptions Protocol(IntelligenceMcpServerOptions options, McpServerHandlers handlers, IntelligenceMcpChanges.Collection signal)
        {
            return new McpServerOptions
            {
                ServerInfo = new Implementation
                {
                    Name = options.Name,
                    Title = string.IsNullOrWhiteSpace(options.Title) ? options.Name : options.Title,
                    Version = string.IsNullOrWhiteSpace(options.Version) ? "0.0.0" : options.Version
                },
                ServerInstructions = string.IsNullOrWhiteSpace(options.Instructions) ? null : options.Instructions,
                Capabilities = new ServerCapabilities { Tools = new ToolsCapability { ListChanged = true } },
                Handlers = handlers,
                ToolCollection = signal
            };
        }

        #endregion

        #region Tools

        private ValueTask<ListToolsResult> ListAsync(RequestContext<ListToolsRequestParams> request, CancellationToken cancellationToken)
        {
            var catalog = m_registry.Snapshot();
            m_changes.Listed(catalog.Revision);
            return ValueTask.FromResult(new ListToolsResult
            {
                Tools = catalog.Tools.Where(IsOffered).Select(tool => IntelligenceMcpTools.Describe(tool.Definition)).ToList()
            });
        }

        private async ValueTask<CallToolResult> CallAsync(RequestContext<CallToolRequestParams> request, CancellationToken cancellationToken)
        {
            var parameters = request.Params ?? throw new McpProtocolException("a call names its tool", McpErrorCode.InvalidParams);
            var tool = m_registry.Snapshot().Find(parameters.Name);
            if (tool is null || !IsOffered(tool))
                throw new McpProtocolException($"there is no tool '{parameters.Name}' here; tools/list names those there are", McpErrorCode.InvalidParams);

            var call = new IntelligenceToolInvocation(parameters.Name, ArgumentsOf(parameters.Arguments))
            {
                CallId = request.JsonRpcRequest.Id.ToString(), SessionId = m_id, Origin = m_options.Origin, Principal = m_options.Principal,
                Caller = IntelligenceMcpTools.NameOf(request.Server.ClientInfo)
            };

            // Steps are told to a client that asked for them, by the token it gave, and every one of them before the answer.
            if (parameters.ProgressToken is not { } token)
                return IntelligenceMcpTools.Answer(tool.Definition, await m_calls.RunAsync(call, null, cancellationToken).ConfigureAwait(false));

            var progress = new IntelligenceMcpProgress(step => request.Server.NotifyProgressAsync(token, step, cancellationToken: cancellationToken));
            try
            {
                return IntelligenceMcpTools.Answer(tool.Definition, await m_calls.RunAsync(call, progress, cancellationToken).ConfigureAwait(false));
            }
            finally
            {
                await progress.DrainAsync().ConfigureAwait(false);
            }
        }

        private bool IsOffered(IntelligenceToolCatalogEntry tool)
        {
            return m_options.Offers?.Invoke(tool) ?? true;
        }

        // The client left and is answered: the calls it left behind that did not end are given up.
        private static async Task LeaveAsync(Task carried, CancellationTokenSource session)
        {
            await carried.ConfigureAwait(false);
            await session.CancelAsync().ConfigureAwait(false);
        }

        // The arguments as the one object a tool reads; written by hand, so a trimmed build needs no reflection.
        private static JsonElement ArgumentsOf(IDictionary<string, JsonElement>? arguments)
        {
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream))
            {
                writer.WriteStartObject();
                foreach (var (name, value) in arguments ?? new Dictionary<string, JsonElement>())
                {
                    writer.WritePropertyName(name);
                    value.WriteTo(writer);
                }

                writer.WriteEndObject();
            }

            using var document = JsonDocument.Parse(stream.ToArray());
            return document.RootElement.Clone();
        }

        #endregion
    }
}
