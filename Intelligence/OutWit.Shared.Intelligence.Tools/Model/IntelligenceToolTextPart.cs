using System;
using OutWit.Common.Abstract;

namespace OutWit.Shared.Intelligence.Tools.Model
{
    /// <summary>
    /// A part of a tool's answer that is text.
    /// </summary>
    public sealed class IntelligenceToolTextPart : IntelligenceToolPart
    {
        #region Constructors

        /// <summary>
        /// Creates the part.
        /// </summary>
        /// <param name="text">The text.</param>
        public IntelligenceToolTextPart(string text)
        {
            Text = text ?? string.Empty;
        }

        #endregion

        #region ModelBase

        /// <inheritdoc />
        public override bool Is(ModelBase modelBase, double tolerance = DEFAULT_TOLERANCE)
        {
            return modelBase is IntelligenceToolTextPart other && string.Equals(Text, other.Text, StringComparison.Ordinal);
        }

        /// <inheritdoc />
        public override IntelligenceToolTextPart Clone()
        {
            return new IntelligenceToolTextPart(Text);
        }

        #endregion

        #region Properties

        /// <summary>
        /// The text.
        /// </summary>
        public string Text { get; }

        #endregion
    }
}
