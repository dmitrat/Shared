using System;
using OutWit.Common.Abstract;

namespace OutWit.Shared.Intelligence.Tools.Model
{
    /// <summary>
    /// What a host's policy decided about one call, and why.
    /// </summary>
    public sealed class IntelligenceToolDecision : ModelBase
    {
        #region Constants

        /// <summary>
        /// The call may run. Shared by every caller, so it cannot be changed.
        /// </summary>
        public static readonly IntelligenceToolDecision ALLOW = new() { Kind = IntelligenceToolDecisionKind.Allow };

        #endregion

        #region Functions

        /// <summary>
        /// The call must not run.
        /// </summary>
        /// <param name="reason">Why, for the caller.</param>
        /// <returns>The decision.</returns>
        public static IntelligenceToolDecision Deny(string reason)
        {
            return new IntelligenceToolDecision { Kind = IntelligenceToolDecisionKind.Deny, Reason = reason ?? string.Empty };
        }

        /// <summary>
        /// The call may run only after a person approves it.
        /// </summary>
        /// <param name="reason">What is to be approved, for the person and the caller.</param>
        /// <returns>The decision.</returns>
        public static IntelligenceToolDecision RequireApproval(string reason)
        {
            return new IntelligenceToolDecision { Kind = IntelligenceToolDecisionKind.RequireApproval, Reason = reason ?? string.Empty };
        }

        #endregion

        #region ModelBase

        /// <inheritdoc />
        public override bool Is(ModelBase modelBase, double tolerance = DEFAULT_TOLERANCE)
        {
            return modelBase is IntelligenceToolDecision other && Kind == other.Kind && string.Equals(Reason, other.Reason, StringComparison.Ordinal);
        }

        /// <inheritdoc />
        public override IntelligenceToolDecision Clone()
        {
            return new IntelligenceToolDecision { Kind = Kind, Reason = Reason };
        }

        #endregion

        #region Properties

        /// <summary>
        /// What was decided.
        /// </summary>
        public IntelligenceToolDecisionKind Kind { get; init; }

        /// <summary>
        /// Why, for the caller; empty for a call allowed.
        /// </summary>
        public string Reason { get; init; } = string.Empty;

        #endregion
    }
}
