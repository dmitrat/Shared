using System;
using OutWit.Common.Abstract;
using OutWit.Common.Values;

namespace OutWit.Shared.Intelligence.Providers.Model
{
    /// <summary>
    /// A model's answer to one request, in vendor-neutral terms.
    /// </summary>
    public sealed class IntelligenceResponse : ModelBase
    {
        #region ModelBase

        /// <inheritdoc />
        public override bool Is(ModelBase modelBase, double tolerance = DEFAULT_TOLERANCE)
        {
            return modelBase is IntelligenceResponse other && Stop == other.Stop &&
                   string.Equals(Text, other.Text, StringComparison.Ordinal) &&
                   string.Equals(ModelId, other.ModelId, StringComparison.Ordinal) &&
                   InputTokens.Is(other.InputTokens) && OutputTokens.Is(other.OutputTokens);
        }

        /// <inheritdoc />
        public override IntelligenceResponse Clone()
        {
            return new IntelligenceResponse
            {
                Stop = Stop, Text = Text, ModelId = ModelId, InputTokens = InputTokens, OutputTokens = OutputTokens
            };
        }

        #endregion

        #region Properties

        /// <summary>
        /// Why the model stopped.
        /// </summary>
        public IntelligenceStopKind Stop { get; set; }

        /// <summary>
        /// The answer's text when the model gave exactly one text part, else null.
        /// </summary>
        public string? Text { get; set; }

        /// <summary>
        /// The model the service says answered.
        /// </summary>
        public string ModelId { get; set; } = string.Empty;

        /// <summary>
        /// Input tokens the service counted.
        /// </summary>
        public int InputTokens { get; set; }

        /// <summary>
        /// Output tokens the service counted.
        /// </summary>
        public int OutputTokens { get; set; }

        #endregion
    }
}
