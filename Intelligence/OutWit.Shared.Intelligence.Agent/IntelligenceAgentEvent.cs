using System;
using System.Collections.Generic;
using OutWit.Common.Abstract;
using OutWit.Shared.Intelligence.Providers;
using OutWit.Shared.Intelligence.Tools;

namespace OutWit.Shared.Intelligence.Agent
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
                   string.Equals(CallId, other.CallId, StringComparison.Ordinal) && (Result?.Is(other.Result!) ?? other.Result is null) &&
                   (Usage?.Is(other.Usage!) ?? other.Usage is null) && Share == other.Share && IsApproved == other.IsApproved;
        }

        /// <inheritdoc />
        public override IntelligenceAgentEvent Clone()
        {
            return new IntelligenceAgentEvent
            {
                SessionId = SessionId, TurnId = TurnId, Sequence = Sequence, Kind = Kind, Text = Text, ToolName = ToolName, CallId = CallId,
                Result = Result?.Clone(), Usage = Usage?.Clone(), Share = Share, IsApproved = IsApproved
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

        /// <summary>Text: the model's, a step's words, the turn's answer, or why it failed.</summary>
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

        #endregion
    }
}
