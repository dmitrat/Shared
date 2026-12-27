using System;
using System.Threading;
using System.Threading.Tasks;
using OutWit.Shared.Intelligence.Agent.Model;
using OutWit.Shared.Intelligence.Providers.Interfaces;

namespace OutWit.Shared.Intelligence.Agent
{
    /// <summary>
    /// How long a session's request may be before its older turns are summed up: the host's number, or what the provider knows
    /// of the model's context, less the room an answer needs. One belongs to a session.
    /// </summary>
    internal sealed class IntelligenceAgentRoom
    {
        #region Fields

        private readonly IntelligenceAgentSessionOptions m_options;

        private int? m_context;

        private bool m_isKnown;

        #endregion

        #region Constructors

        public IntelligenceAgentRoom(IntelligenceAgentSessionOptions options)
        {
            m_options = options;
        }

        #endregion

        #region Functions

        /// <summary>
        /// The most tokens of a request.
        /// </summary>
        /// <param name="token">Ends the asking.</param>
        /// <returns>The tokens; null when no one knows.</returns>
        public async Task<int?> LimitAsync(CancellationToken token)
        {
            if (m_options.Compaction?.AtTokens is { } given)
                return given;

            if (!m_isKnown && m_options.Provider is IIntelligenceModelCatalog catalog)
            {
                var model = await catalog.FindAsync(m_options.ModelId, token).ConfigureAwait(false);
                m_context = model?.GivenContextTokens ?? model?.ContextTokens;

                // What a server gives a model it has not loaded is known only once it has.
                m_isKnown = model is null || model.GivenContextTokens is not null || model.IsLoaded is null;
            }

            if (m_context is not { } context)
                return null;

            var forAnswer = Math.Min(m_options.Budget.MaximumOutputTokens, context / 2);
            return Math.Min(context - forAnswer, (int)(context * 0.8));
        }

        #endregion
    }
}
