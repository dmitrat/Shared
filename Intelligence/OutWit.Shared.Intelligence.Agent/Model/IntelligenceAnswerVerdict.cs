using System;
using OutWit.Common.Abstract;

namespace OutWit.Shared.Intelligence.Agent.Model
{
    /// <summary>
    /// What a host's review decided of the model's answer.
    /// </summary>
    public sealed class IntelligenceAnswerVerdict : ModelBase
    {
        #region Constants

        /// <summary>
        /// The answer stands. Shared by every caller, so it cannot be changed.
        /// </summary>
        public static readonly IntelligenceAnswerVerdict ACCEPT = new() { Kind = IntelligenceAnswerVerdictKind.Accept };

        #endregion

        #region Functions

        /// <summary>
        /// The model answers once more. In one turn that is done once: asked for again, the turn fails.
        /// </summary>
        /// <param name="why">What was wrong with the answer, for the model to read.</param>
        /// <returns>The verdict.</returns>
        public static IntelligenceAnswerVerdict AskAgain(string why)
        {
            return new IntelligenceAnswerVerdict { Kind = IntelligenceAnswerVerdictKind.AskAgain, Text = why ?? string.Empty };
        }

        /// <summary>
        /// The host's words are the answer, in the history too.
        /// </summary>
        /// <param name="text">The words.</param>
        /// <returns>The verdict.</returns>
        /// <exception cref="ArgumentException">There are no words.</exception>
        public static IntelligenceAnswerVerdict Replace(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                throw new ArgumentException("an answer that takes another's place says something", nameof(text));

            return new IntelligenceAnswerVerdict { Kind = IntelligenceAnswerVerdictKind.Replace, Text = text };
        }

        #endregion

        #region ModelBase

        /// <inheritdoc />
        public override bool Is(ModelBase modelBase, double tolerance = DEFAULT_TOLERANCE)
        {
            return modelBase is IntelligenceAnswerVerdict other && Kind == other.Kind && string.Equals(Text, other.Text, StringComparison.Ordinal);
        }

        /// <inheritdoc />
        public override IntelligenceAnswerVerdict Clone()
        {
            return new IntelligenceAnswerVerdict { Kind = Kind, Text = Text };
        }

        #endregion

        #region Properties

        /// <summary>
        /// What was decided.
        /// </summary>
        public IntelligenceAnswerVerdictKind Kind { get; private init; }

        /// <summary>
        /// The remark for the model, or the words that take the answer's place; empty for an answer that stands.
        /// </summary>
        public string Text { get; private init; } = string.Empty;

        #endregion
    }
}
