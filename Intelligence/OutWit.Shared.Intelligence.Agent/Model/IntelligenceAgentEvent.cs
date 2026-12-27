using System;
using System.Collections.Generic;
using System.Linq;
using OutWit.Common.Abstract;
using OutWit.Common.Values;
using OutWit.Shared.Intelligence.Providers.Model;
using OutWit.Shared.Intelligence.Tools.Model;

namespace OutWit.Shared.Intelligence.Agent.Model
{
    /// <summary>
    /// One event of an agent's turn, in order: the session, the turn, its place in the turn, what it says. Events tell
    /// what happened; observing them makes nothing happen.
    /// </summary>
    public sealed class IntelligenceAgentEvent : ModelBase
    {
        #region ModelBase

        /// <inheritdoc />
        public override bool Is(ModelBase modelBase, double tolerance = DEFAULT_TOLERANCE)
        {
            return modelBase is IntelligenceAgentEvent other && string.Equals(SessionId, other.SessionId, StringComparison.Ordinal) &&
                   string.Equals(TurnId, other.TurnId, StringComparison.Ordinal) && Sequence == other.Sequence && Kind == other.Kind &&
                   string.Equals(Text, other.Text, StringComparison.Ordinal) && string.Equals(ToolName, other.ToolName, StringComparison.Ordinal) &&
                   string.Equals(CallId, other.CallId, StringComparison.Ordinal) && Result.Check(other.Result) &&
                   Usage.Check(other.Usage) && Share == other.Share && IsApproved == other.IsApproved && Ending == other.Ending &&
                   TransportError == other.TransportError && RetryAfter == other.RetryAfter && Capability == other.Capability &&
                   IsContinuationDropped == other.IsContinuationDropped && Messages.Count == other.Messages.Count &&
                   Messages.Zip(other.Messages).All(pair => pair.First.Is(pair.Second, tolerance)) && Question.Check(other.Question) && Answer.Check(other.Answer) &&
                   Untold.Count == other.Untold.Count && Untold.Zip(other.Untold).All(pair => pair.First.Is(pair.Second, tolerance));
        }

        /// <inheritdoc />
        public override IntelligenceAgentEvent Clone()
        {
            return new IntelligenceAgentEvent
            {
                SessionId = SessionId, TurnId = TurnId, Sequence = Sequence, Kind = Kind, Text = Text, ToolName = ToolName, CallId = CallId,
                Result = Result?.Clone(), Usage = Usage?.Clone(), Share = Share, IsApproved = IsApproved,
                Ending = Ending, TransportError = TransportError, RetryAfter = RetryAfter, Capability = Capability,
                IsContinuationDropped = IsContinuationDropped, Messages = Messages.Select(message => message.Clone()).ToList(),
                Question = Question?.Clone(), Answer = Answer?.Clone(), Untold = Untold.Select(message => message.Clone()).ToList()
            };
        }

        #endregion

        #region Properties

        /// <summary>The session.</summary>
        public string SessionId { get; set; } = string.Empty;

        /// <summary>The turn.</summary>
        public string TurnId { get; set; } = string.Empty;

        /// <summary>The event's place in its turn, from 0.</summary>
        public long Sequence { get; set; }

        /// <summary>What the event says.</summary>
        public IntelligenceAgentEventKind Kind { get; set; }

        /// <summary>Text: the model's, a step's words, the turn's answer, or why it failed, in English, for a log.</summary>
        public string? Text { get; set; }

        /// <summary>The tool, for a tool's events.</summary>
        public string? ToolName { get; set; }

        /// <summary>The model's id of the call, for a tool's events.</summary>
        public string? CallId { get; set; }

        /// <summary>The call's result, at ToolCompleted.</summary>
        public IntelligenceToolResult? Result { get; set; }

        /// <summary>The tokens the turn spent, at its end; a count not known is null.</summary>
        public IntelligenceUsage? Usage { get; set; }

        /// <summary>The share of a tool's work done, at ToolProgress, where known.</summary>
        public double? Share { get; set; }

        /// <summary>The person's decision, at ApprovalResolved.</summary>
        public bool? IsApproved { get; set; }

        /// <summary>The model's question to the person, at QuestionAsked.</summary>
        public IntelligenceQuestion? Question { get; set; }

        /// <summary>The person's answer, at QuestionAnswered; null when they gave none.</summary>
        public IntelligenceAnswer? Answer { get; set; }

        /// <summary>
        /// Why the turn ended, at its end. An answer the host's words took the place of keeps the model's own ending, and the
        /// turn is completed all the same.
        /// </summary>
        public IntelligenceTurnEnding? Ending { get; set; }

        /// <summary>What went wrong with the service, at the end of a turn that failed for it.</summary>
        public IntelligenceTransportErrorCode? TransportError { get; set; }

        /// <summary>How long the service asks to wait, at the end of a turn that reached its limit, when it said so.</summary>
        public TimeSpan? RetryAfter { get; set; }

        /// <summary>What the model cannot do, at the end of a turn that needed it.</summary>
        public IntelligenceCapability? Capability { get; set; }

        /// <summary>
        /// The messages the turn added to the history, at its end: what a host that keeps the conversation keeps
        /// (<c>IntelligenceMessageJson</c>). Empty for a turn the model never answered, which leaves the history as
        /// it was; but a summary made before it failed is kept.
        /// </summary>
        public IReadOnlyList<IntelligenceMessage> Messages { get; set; } = [];

        /// <summary>
        /// What was added while the turn ran and is not in the history, at the turn's end, in order: the turn ended before the
        /// model was told of it, or the model answered nothing. A host says it in the next turn, or shows that it was not said.
        /// </summary>
        public IReadOnlyList<IntelligenceMessage> Untold { get; set; } = [];

        /// <summary>
        /// Whether the service would not take back the reasoning the earlier messages carried for it, at the turn's end: a
        /// host that keeps them may clear their continuations, or each opening of the conversation meets the same refusal
        /// once.
        /// </summary>
        public bool IsContinuationDropped { get; set; }

        #endregion
    }
}
