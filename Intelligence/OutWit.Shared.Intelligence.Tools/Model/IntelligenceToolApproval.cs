using System;
using OutWit.Common.Abstract;

namespace OutWit.Shared.Intelligence.Tools.Model
{
    /// <summary>
    /// A person's approval of one call, as the host recorded it: which proposal, who approved and when. Set on an
    /// invocation by the host alone, after its own approval workflow; a model's words or a client's claim are never an
    /// approval. A policy that requires approval allows the call that carries its own.
    /// </summary>
    public sealed class IntelligenceToolApproval : ModelBase
    {
        #region ModelBase

        /// <inheritdoc />
        public override bool Is(ModelBase modelBase, double tolerance = DEFAULT_TOLERANCE)
        {
            return modelBase is IntelligenceToolApproval other && string.Equals(ProposalId, other.ProposalId, StringComparison.Ordinal) &&
                   string.Equals(ApprovedBy, other.ApprovedBy, StringComparison.Ordinal) && ApprovedAtUtc == other.ApprovedAtUtc;
        }

        /// <inheritdoc />
        public override IntelligenceToolApproval Clone()
        {
            return new IntelligenceToolApproval { ProposalId = ProposalId, ApprovedBy = ApprovedBy, ApprovedAtUtc = ApprovedAtUtc };
        }

        #endregion

        #region Properties

        /// <summary>
        /// The proposal approved: the host's id of the exact call shown to the person.
        /// </summary>
        public string ProposalId { get; set; } = string.Empty;

        /// <summary>
        /// Who approved it, as the host knows them; null when the host has no principal.
        /// </summary>
        public string? ApprovedBy { get; set; }

        /// <summary>
        /// When it was approved.
        /// </summary>
        public DateTime ApprovedAtUtc { get; set; }

        #endregion
    }
}
