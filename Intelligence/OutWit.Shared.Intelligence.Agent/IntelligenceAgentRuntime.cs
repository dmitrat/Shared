using System;
using Microsoft.Extensions.Logging;
using OutWit.Shared.Intelligence.Tools;

namespace OutWit.Shared.Intelligence.Agent
{
    /// <summary>
    /// The agent runtime over the host's tool registry and dispatcher.
    /// </summary>
    public sealed class IntelligenceAgentRuntime : IIntelligenceAgentRuntime
    {
        #region Fields

        private readonly IIntelligenceToolRegistry m_registry;

        private readonly IIntelligenceToolDispatcher m_dispatcher;

        private readonly ILogger? m_logger;

        #endregion

        #region Constructors

        /// <summary>
        /// Creates the runtime.
        /// </summary>
        /// <param name="registry">The tools offered.</param>
        /// <param name="dispatcher">The one way a call reaches a tool.</param>
        /// <param name="logger">Where a session logs safe facts; null for nowhere.</param>
        public IntelligenceAgentRuntime(IIntelligenceToolRegistry registry, IIntelligenceToolDispatcher dispatcher, ILogger? logger = null)
        {
            m_registry = registry ?? throw new ArgumentNullException(nameof(registry));
            m_dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
            m_logger = logger;
        }

        #endregion

        #region IIntelligenceAgentRuntime

        /// <inheritdoc />
        public IIntelligenceAgentSession OpenSession(IntelligenceAgentSessionOptions options)
        {
            return new IntelligenceAgentSession(options ?? throw new ArgumentNullException(nameof(options)), m_registry, m_dispatcher, m_logger);
        }

        #endregion
    }
}
