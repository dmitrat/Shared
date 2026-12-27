using System;
using System.Collections.Generic;
using System.Linq;
using OutWit.Common.Abstract;
using OutWit.Shared.Intelligence.Agent.Interfaces;
using OutWit.Shared.Intelligence.Providers.Interfaces;
using OutWit.Shared.Intelligence.Providers.Model;
using OutWit.Shared.Intelligence.Tools.Model;

namespace OutWit.Shared.Intelligence.Agent.Model
{
    /// <summary>
    /// What a session is opened with, fixed for its life: the model and its provider, the host's instructions, the
    /// budget of a turn, which tools are offered, where the application's state comes from, and who approves a call that
    /// needs a person. A different model is a different session: one opened with the history of the other goes on from it.
    /// The services it names (the provider, the filter of offers, the context providers, the brokers, the review) are
    /// compared and copied by reference.
    /// </summary>
    public sealed class IntelligenceAgentSessionOptions : ModelBase
    {
        #region ModelBase

        /// <inheritdoc />
        public override bool Is(ModelBase modelBase, double tolerance = DEFAULT_TOLERANCE)
        {
            return modelBase is IntelligenceAgentSessionOptions other && ReferenceEquals(Provider, other.Provider) &&
                   string.Equals(ModelId, other.ModelId, StringComparison.Ordinal) && string.Equals(Instructions, other.Instructions, StringComparison.Ordinal) &&
                   Reasoning == other.Reasoning && Budget.Is(other.Budget, tolerance) && IsStreamed == other.IsStreamed && ReferenceEquals(Offers, other.Offers) &&
                   Context.Count == other.Context.Count && Context.Zip(other.Context).All(pair => ReferenceEquals(pair.First, pair.Second)) &&
                   ReferenceEquals(Approvals, other.Approvals) && ReferenceEquals(Questions, other.Questions) && string.Equals(Principal, other.Principal, StringComparison.Ordinal) &&
                   string.Equals(Origin, other.Origin, StringComparison.Ordinal) && string.Equals(Label, other.Label, StringComparison.Ordinal) &&
                   ReferenceEquals(Review, other.Review) && (Compaction is null ? other.Compaction is null : other.Compaction is not null && Compaction.Is(other.Compaction, tolerance)) &&
                   string.Equals(SessionId, other.SessionId, StringComparison.Ordinal) &&
                   History.Count == other.History.Count && History.Zip(other.History).All(pair => pair.First.Is(pair.Second, tolerance));
        }

        /// <inheritdoc />
        public override IntelligenceAgentSessionOptions Clone()
        {
            return new IntelligenceAgentSessionOptions
            {
                Provider = Provider, ModelId = ModelId, Instructions = Instructions, Reasoning = Reasoning, Budget = Budget.Clone(), IsStreamed = IsStreamed,
                Offers = Offers, Context = Context.ToArray(), Approvals = Approvals, Questions = Questions, Principal = Principal, Origin = Origin, Label = Label,
                Review = Review, Compaction = Compaction?.Clone(), SessionId = SessionId, History = History.Select(message => message.Clone()).ToArray()
            };
        }

        #endregion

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

        /// <summary>
        /// Which of the catalog's tools the model is offered; null offers all. The tools offered are chosen when the session
        /// opens and stay its life: the filter is asked again at each call, and a tool it no longer lets through is answered
        /// as not available.
        /// </summary>
        public Func<IntelligenceToolCatalogEntry, bool>? Offers { get; init; }

        /// <summary>
        /// Where the application's state comes from, each asked at every turn; what has not changed since the model was last
        /// told is not told again.
        /// </summary>
        public IReadOnlyList<IIntelligenceContextProvider> Context { get; init; } = [];

        /// <summary>Who asks a person to approve a call; null runs no call that needs approval.</summary>
        public IIntelligenceApprovalBroker? Approvals { get; init; }

        /// <summary>
        /// Who puts the model's questions to the person: with it the model is offered <see cref="IntelligenceQuestion.TOOL_NAME"/>;
        /// null offers no way to ask.
        /// </summary>
        public IIntelligenceQuestionBroker? Questions { get; init; }

        /// <summary>Who looks at the model's answer before a turn ends with it; null when no one does.</summary>
        public IIntelligenceAnswerReview? Review { get; init; }

        /// <summary>
        /// How older turns are summed up when the conversation no longer fits the model; null never does, and a turn that does not
        /// fit ends as <see cref="IntelligenceTurnEnding.ContextFull"/>.
        /// </summary>
        public IntelligenceAgentCompaction? Compaction { get; init; }

        /// <summary>
        /// The conversation the session goes on from: the messages the turns of an earlier one handed out
        /// (<see cref="IntelligenceAgentEvent.Messages"/>), kept by the host. It may have been held with another model or
        /// another provider: what only that one can read is not sent to this one.
        /// </summary>
        public IReadOnlyList<IntelligenceMessage> History { get; init; } = [];

        /// <summary>The session's id, for a conversation that has one; null gives it a new one.</summary>
        public string? SessionId { get; init; }

        /// <summary>Who the session acts for, as the host knows them.</summary>
        public string? Principal { get; init; }

        /// <summary>Where the dispatcher is told a call comes from.</summary>
        public string Origin { get; init; } = "agent";

        /// <summary>A safe name of the session's requests for logs.</summary>
        public string Label { get; init; } = "agent";

        #endregion
    }
}
