using System;
using System.Collections.Generic;
using OutWit.Common.Abstract;
using OutWit.Shared.Intelligence.Providers;
using OutWit.Shared.Intelligence.Tools;

namespace OutWit.Shared.Intelligence.Agent
{
    /// <summary>
    /// A compact picture of part of the application's state, as one context provider sees it now: data for the model,
    /// never instructions, bounded, with the revision it was taken at.
    /// </summary>
    public sealed class IntelligenceContextSnapshot : ModelBase
    {
        #region ModelBase

        /// <inheritdoc />
        public override bool Is(ModelBase modelBase, double tolerance = DEFAULT_TOLERANCE)
        {
            return modelBase is IntelligenceContextSnapshot other && string.Equals(ProviderId, other.ProviderId, StringComparison.Ordinal) &&
                   Revision == other.Revision && string.Equals(Text, other.Text, StringComparison.Ordinal);
        }

        /// <inheritdoc />
        public override IntelligenceContextSnapshot Clone()
        {
            return new IntelligenceContextSnapshot { ProviderId = ProviderId, Revision = Revision, Text = Text };
        }

        #endregion

        #region Properties

        /// <summary>The provider that took it.</summary>
        public string ProviderId { get; set; } = string.Empty;

        /// <summary>The revision of the state it shows.</summary>
        public long Revision { get; set; }

        /// <summary>The picture: short text or JSON.</summary>
        public string Text { get; set; } = string.Empty;

        #endregion
    }
}
