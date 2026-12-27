using System;
using System.Collections.Generic;
using System.Linq;
using OutWit.Common.Abstract;
using OutWit.Common.Values;

namespace OutWit.Shared.Intelligence.Providers.Model
{
    /// <summary>
    /// Text in a message: what the one who speaks says, or, in a person's message, the application's state the host says
    /// beside their words.
    /// </summary>
    public sealed class IntelligenceTextPart : IntelligencePart
    {
        #region Constructors

        /// <summary>
        /// Creates the part.
        /// </summary>
        /// <param name="text">The text.</param>
        public IntelligenceTextPart(string text)
        {
            Text = text ?? string.Empty;
        }

        #endregion

        #region ModelBase

        /// <inheritdoc />
        public override bool Is(ModelBase modelBase, double tolerance = DEFAULT_TOLERANCE)
        {
            return modelBase is IntelligenceTextPart other && string.Equals(Text, other.Text, StringComparison.Ordinal) && IsContext == other.IsContext &&
                   string.Equals(ContextMark, other.ContextMark, StringComparison.Ordinal);
        }

        /// <inheritdoc />
        public override IntelligenceTextPart Clone()
        {
            return new IntelligenceTextPart(Text) { IsContext = IsContext, ContextMark = ContextMark };
        }

        #endregion

        #region Properties

        /// <summary>
        /// The text.
        /// </summary>
        public string Text { get; }

        /// <summary>
        /// Whether the text is the application's state, said by the host beside a person's words, and not the words
        /// themselves. A provider sends it as any text; a host that shows the conversation leaves it out.
        /// </summary>
        public bool IsContext { get; init; }

        /// <summary>
        /// What the one that told the application's state notes with it, to know later what was told: opaque, kept with
        /// the message, never sent. Null when nothing.
        /// </summary>
        public string? ContextMark { get; init; }

        #endregion
    }
}
