using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol.Protocol;
using OutWit.Shared.Intelligence.Mcp.Model;
using OutWit.Shared.Intelligence.Tools.Interfaces;

namespace OutWit.Shared.Intelligence.Mcp
{
    /// <summary>
    /// The application's tools for agents outside it, over the Model Context Protocol: it lists what the registry holds and
    /// makes every call through the host's dispatcher, so the arguments are held to the tool's schema, the host's policy
    /// decides and every ending is typed, as for an agent inside. A call that did not succeed is an error result in words, and
    /// the session goes on; a tool that is not there is an error of the protocol. One server serves any number of clients,
    /// each over a transport of its own: stdio, or the pipe of an <see cref="IntelligenceMcpListener"/>.
    /// </summary>
    public sealed class IntelligenceMcpServer
    {
        #region Fields

        private readonly IIntelligenceToolRegistry m_registry;

        private readonly IIntelligenceToolDispatcher m_dispatcher;

        private readonly IntelligenceMcpServerOptions m_options;

        private readonly ILoggerFactory m_loggers;

        #endregion

        #region Constructors

        /// <summary>
        /// Creates the server.
        /// </summary>
        /// <param name="registry">The tools, read at every listing and call.</param>
        /// <param name="dispatcher">The host's dispatcher over the same registry: every call goes through it.</param>
        /// <param name="options">Who the server is and what it lets in; copied.</param>
        /// <param name="loggers">Where the server and the protocol log; null for nowhere. Never the standard output, which a stdio client reads.</param>
        /// <exception cref="ArgumentException">The options name no server.</exception>
        public IntelligenceMcpServer(IIntelligenceToolRegistry registry, IIntelligenceToolDispatcher dispatcher, IntelligenceMcpServerOptions options,
            ILoggerFactory? loggers = null)
        {
            m_registry = registry ?? throw new ArgumentNullException(nameof(registry));
            m_dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
            ArgumentNullException.ThrowIfNull(options);
            ArgumentException.ThrowIfNullOrWhiteSpace(options.Name);
            m_options = options.Clone();
            m_loggers = loggers ?? NullLoggerFactory.Instance;
        }

        #endregion

        #region Functions

        /// <summary>
        /// Serves one client until it leaves or the token is cancelled. The calls a client left behind have
        /// <see cref="IntelligenceMcpServerOptions.Grace"/> to end; then they are cancelled.
        /// </summary>
        /// <param name="transport">The client's transport; the caller disposes of it.</param>
        /// <param name="cancellationToken">Ends the session.</param>
        /// <returns>A task that ends with the session, without an exception when the token was cancelled.</returns>
        public Task RunAsync(ITransport transport, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(transport);
            return new IntelligenceMcpSession(m_registry, m_dispatcher, m_options, m_loggers).RunAsync(transport, cancellationToken);
        }

        #endregion
    }
}
