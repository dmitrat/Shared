using System;
using System.Collections.Generic;
using OutWit.Common.Abstract;

namespace OutWit.Shared.Intelligence.Agent.Model
{
    /// <summary>
    /// A call the host's policy wants a person to approve: the exact tool and arguments, and why. A proposal, not an act:
    /// nothing runs before the person decides, and a decision answers this proposal alone.
    /// </summary>
    public sealed class IntelligenceApprovalRequest : ModelBase
    {
        #region ModelBase

        /// <inheritdoc />
        public override bool Is(ModelBase modelBase, double tolerance = DEFAULT_TOLERANCE)
        {
            return modelBase is IntelligenceApprovalRequest other && string.Equals(ProposalId, other.ProposalId, StringComparison.Ordinal) &&
                   string.Equals(SessionId, other.SessionId, StringComparison.Ordinal) && string.Equals(CallId, other.CallId, StringComparison.Ordinal) &&
                   string.Equals(ToolName, other.ToolName, StringComparison.Ordinal) &&
                   string.Equals(Arguments, other.Arguments, StringComparison.Ordinal) && string.Equals(Reason, other.Reason, StringComparison.Ordinal) &&
                   string.Equals(Origin, other.Origin, StringComparison.Ordinal) && string.Equals(Caller, other.Caller, StringComparison.Ordinal);
        }

        /// <inheritdoc />
        public override IntelligenceApprovalRequest Clone()
        {
            return new IntelligenceApprovalRequest
            {
                ProposalId = ProposalId, SessionId = SessionId, CallId = CallId, ToolName = ToolName, Arguments = Arguments, Reason = Reason,
                Origin = Origin, Caller = Caller
            };
        }

        #endregion

        #region Properties

        /// <summary>The proposal's id: the host's, for this call alone.</summary>
        public string ProposalId { get; set; } = Guid.NewGuid().ToString("N");

        /// <summary>The session that proposes it.</summary>
        public string SessionId { get; set; } = string.Empty;

        /// <summary>The model's id of the call, as the turn's events carry it: what ties the proposal to the call shown.</summary>
        public string? CallId { get; set; }

        /// <summary>The tool.</summary>
        public string ToolName { get; set; } = string.Empty;

        /// <summary>The arguments, JSON, exactly as they would run.</summary>
        public string Arguments { get; set; } = "{}";

        /// <summary>Why the policy wants approval.</summary>
        public string Reason { get; set; } = string.Empty;

        /// <summary>Where the call came from, as the host names it (<c>agent</c>, <c>mcp</c>).</summary>
        public string Origin { get; set; } = string.Empty;

        /// <summary>The program outside the application that makes the call, by the name it gives itself: to be shown as that; null for a call from inside.</summary>
        public string? Caller { get; set; }

        #endregion
    }
}
