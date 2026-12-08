using System;
using OutWit.Common.Abstract;
using OutWit.Common.Values;

namespace OutWit.Shared.Intelligence.Tools.Model
{
    /// <summary>
    /// How far a call has come: what it is at, and the share of the work done where that is known.
    /// </summary>
    public sealed class IntelligenceToolStep : ModelBase
    {
        #region Constructors

        /// <summary>
        /// Creates an empty step.
        /// </summary>
        public IntelligenceToolStep()
        {
        }

        /// <summary>
        /// Creates a step.
        /// </summary>
        /// <param name="words">What the call is at.</param>
        /// <param name="share">The share of the work done, 0 to 1; null when not known.</param>
        public IntelligenceToolStep(string words, double? share = null)
        {
            Words = words ?? string.Empty;
            Share = share;
        }

        #endregion

        #region ModelBase

        /// <inheritdoc />
        public override bool Is(ModelBase modelBase, double tolerance = DEFAULT_TOLERANCE)
        {
            return modelBase is IntelligenceToolStep other &&
                   string.Equals(Words, other.Words, StringComparison.Ordinal) &&
                   Share.Is(other.Share, tolerance);
        }

        /// <inheritdoc />
        public override IntelligenceToolStep Clone()
        {
            return new IntelligenceToolStep(Words, Share);
        }

        #endregion

        #region Properties

        /// <summary>
        /// What the call is at.
        /// </summary>
        public string Words { get; set; } = string.Empty;

        /// <summary>
        /// The share of the work done, 0 to 1; null when not known.
        /// </summary>
        public double? Share { get; set; }

        #endregion
    }
}
