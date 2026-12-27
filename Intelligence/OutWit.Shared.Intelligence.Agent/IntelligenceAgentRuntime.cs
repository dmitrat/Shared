using System;
using Microsoft.Extensions.Logging;
using OutWit.Shared.Intelligence.Agent.Interfaces;
using OutWit.Shared.Intelligence.Agent.Model;
using OutWit.Shared.Intelligence.Providers.Utils;
using OutWit.Shared.Intelligence.Tools.Interfaces;

namespace OutWit.Shared.Intelligence.Agent
{
    /// <summary>
    /// The agent runtime over the host's tool registry and dispatcher.
    /// </summary>
    public sealed class IntelligenceAgentRuntime : IIntelligenceAgentRuntime
    {
        #region Constants

        /// <summary>
        /// The session's own tool that finds the deferred tools, where the model's service does not search among them itself.
        /// </summary>
        public const string FIND_TOOLS = "tools_find";

        #endregion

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

        #region Tools

        // A budget is checked before anything is asked of the model or of a tool: a limit that cannot hold is refused, not
        // taken for no limit. The turn's time keeps its documented reading (zero or less is none).
        private static string? WhyNot(IntelligenceAgentBudget budget)
        {
            if (budget.MaximumModelRounds < 1)
                return $"the budget's MaximumModelRounds is {budget.MaximumModelRounds}; a turn asks the model at least once";

            if (budget.MaximumToolCalls < 0)
                return $"the budget's MaximumToolCalls is {budget.MaximumToolCalls}; the least is 0";

            if (budget.MaximumIdenticalCalls < 1)
                return $"the budget's MaximumIdenticalCalls is {budget.MaximumIdenticalCalls}; the least is 1";

            if (budget.MaximumOutputTokens < 1)
                return $"the budget's MaximumOutputTokens is {budget.MaximumOutputTokens}; the least is 1";

            if (budget.MaximumToolResultCharacters < 0)
                return $"the budget's MaximumToolResultCharacters is {budget.MaximumToolResultCharacters}; the least is 0";

            if (budget.MaximumContextCharacters < 0)
                return $"the budget's MaximumContextCharacters is {budget.MaximumContextCharacters}; the least is 0";

            if (budget.MaximumToolResultImages < 0 || budget.MaximumToolResultImageBytes < 0 || budget.MaximumTurnImages < 0 || budget.MaximumTurnImageBytes < 0)
                return "the budget has a limit of images that is negative; the least is 0";

            return null;
        }

        #endregion

        #region IIntelligenceAgentRuntime

        /// <inheritdoc />
        public IIntelligenceAgentSession OpenSession(IntelligenceAgentSessionOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);
            ArgumentNullException.ThrowIfNull(options.Provider);
            ArgumentNullException.ThrowIfNull(options.Budget);
            if (WhyNot(options.Budget) is { } why)
                throw new ArgumentOutOfRangeException(nameof(options), why);

            if (options.Compaction is { } compaction && (compaction.AtTokens < 1 || compaction.KeepTurns < 0))
                throw new ArgumentOutOfRangeException(nameof(options), "older turns are summed up past at least 1 token, and keep at least 0 of the last");

            if (IntelligenceConversationCheck.HistoryProblem(options.History) is { } problem)
                throw new ArgumentException($"the history is not well formed: {problem}", nameof(options));

            // The session keeps its own copy: options changed after it opened change nothing in it.
            return new IntelligenceAgentSession(options.Clone(), m_registry, m_dispatcher, m_logger);
        }

        #endregion
    }
}
