using System;
using System.Collections.Generic;
using OutWit.Shared.Intelligence.Providers;
using OutWit.Shared.Intelligence.Tools;

namespace OutWit.Shared.Intelligence.Agent
{
    /// <summary>
    /// What a session is opened with, fixed for its life: the model and its provider, the host's instructions, the
    /// budget of a turn, which tools are offered, where the application's state comes from, and who approves a call that
    /// needs a person. A different model is a different session.
    /// </summary>
    public sealed class IntelligenceAgentSessionOptions
    {
        #region Properties

        /// <summary>The provider the model is asked through.</summary>
        public required IIntelligenceConversationProvider Provider { get; init; }

        /// <summary>The model; null for the provider's connection's.</summary>
        public string? ModelId { get; init; }

        /// <summary>The host's instructions: trusted, the only instructions the model gets.</summary>
        public string Instructions { get; init; } = string.Empty;

        /// <summary>How much the model may think.</summary>
        public IntelligenceReasoning Reasoning { get; init; }

        /// <summary>What a turn may spend.</summary>
        public IntelligenceAgentBudget Budget { get; init; } = new();

        /// <summary>Whether the model's answer is told as it comes, where the provider can.</summary>
        public bool IsStreamed { get; init; } = true;

        /// <summary>Which of the catalog's tools the model is offered; null offers all.</summary>
        public Func<IntelligenceToolCatalogEntry, bool>? Offers { get; init; }

        /// <summary>Where the application's state comes from, each asked at every turn.</summary>
        public IReadOnlyList<IIntelligenceContextProvider> Context { get; init; } = [];

        /// <summary>Who asks a person to approve a call; null runs no call that needs approval.</summary>
        public IIntelligenceApprovalBroker? Approvals { get; init; }

        /// <summary>Who the session acts for, as the host knows them.</summary>
        public string? Principal { get; init; }

        /// <summary>Where the dispatcher is told a call comes from.</summary>
        public string Origin { get; init; } = "agent";

        /// <summary>A safe name of the session's requests for logs.</summary>
        public string Label { get; init; } = "agent";

        #endregion
    }
}
