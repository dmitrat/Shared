using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using OutWit.Shared.Intelligence.Mcp.Model;

namespace OutWit.Shared.Intelligence.Mcp
{
    /// <summary>
    /// The server an agent speaks with while the program is not open: it is who the program's server is, lists no tool and
    /// answers every call with the application's words. It also is the one that tells the agent that the list of tools
    /// changed, since it knows how each revision of the protocol does.
    /// </summary>
    internal sealed class IntelligenceMcpStandIn : ITransport
    {
        #region Fields

        private readonly IntelligenceMcpAbsence m_absence;

        private readonly Func<JsonRpcMessage, CancellationToken, Task> m_say;

        private readonly Channel<JsonRpcMessage> m_heard = Channel.CreateUnbounded<JsonRpcMessage>();

        private readonly ConcurrentDictionary<RequestId, bool> m_interrupted = new();

        private readonly IntelligenceMcpChanges.Collection m_signal = new();

        #endregion

        #region Constructors

        /// <summary>
        /// Creates the stand-in.
        /// </summary>
        /// <param name="absence">Its words.</param>
        /// <param name="say">Takes what it says.</param>
        public IntelligenceMcpStandIn(IntelligenceMcpAbsence absence, Func<JsonRpcMessage, CancellationToken, Task> say)
        {
            m_absence = absence;
            m_say = say;
        }

        #endregion

        #region Functions

        /// <summary>
        /// Answers until the token is cancelled.
        /// </summary>
        /// <param name="cancellationToken">Ends it.</param>
        /// <returns>A task that ends with it, without an exception.</returns>
        public async Task RunAsync(CancellationToken cancellationToken)
        {
            try
            {
                var handlers = new McpServerHandlers { ListToolsHandler = (_, _) => ValueTask.FromResult(new ListToolsResult { Tools = [] }), CallToolHandler = Answer };
                await using var server = McpServer.Create(this, IntelligenceMcpSession.Protocol(m_absence.Server, handlers, m_signal), NullLoggerFactory.Instance);
                await server.RunAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // The agent left.
            }
        }

        /// <summary>
        /// Gives it a message of the agent.
        /// </summary>
        /// <param name="message">The message.</param>
        public void Hear(JsonRpcMessage message)
        {
            m_heard.Writer.TryWrite(message);
        }

        /// <summary>
        /// Gives it a call the program did not answer before it closed.
        /// </summary>
        /// <param name="call">The call.</param>
        public void HearInterrupted(JsonRpcRequest call)
        {
            m_interrupted[call.Id] = true;
            Hear(call);
        }

        /// <summary>
        /// Tells the agent that the list of tools is another one now.
        /// </summary>
        public void TellChanged()
        {
            m_signal.Tell();
        }

        #endregion

        #region Tools

        private ValueTask<CallToolResult> Answer(RequestContext<CallToolRequestParams> request, CancellationToken cancellationToken)
        {
            var words = m_interrupted.TryRemove(request.JsonRpcRequest.Id, out _) ? m_absence.InterruptedMessage
                : IsNotAllowed && !string.IsNullOrWhiteSpace(m_absence.NotAllowedMessage) ? m_absence.NotAllowedMessage
                : m_absence.Message;
            return ValueTask.FromResult(new CallToolResult { IsError = true, Content = [new TextContentBlock { Text = words }] });
        }

        #endregion

        #region ITransport

        /// <inheritdoc />
        public Task SendMessageAsync(JsonRpcMessage message, CancellationToken cancellationToken = default)
        {
            return m_say(message, cancellationToken);
        }

        /// <inheritdoc />
        public ValueTask DisposeAsync()
        {
            m_heard.Writer.TryComplete();
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc />
        public string? SessionId => null;

        /// <inheritdoc />
        public ChannelReader<JsonRpcMessage> MessageReader => m_heard.Reader;

        #endregion

        #region Properties

        /// <summary>Whether the program is there and does not let this user in.</summary>
        public bool IsNotAllowed { get; set; }

        #endregion
    }
}
