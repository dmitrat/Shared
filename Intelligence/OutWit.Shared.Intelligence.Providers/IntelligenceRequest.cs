using System;
using OutWit.Common.Abstract;
using OutWit.Common.Values;

namespace OutWit.Shared.Intelligence.Providers
{
    /// <summary>
    /// One structured request a caller asks a provider to send.
    /// </summary>
    public sealed class IntelligenceRequest : ModelBase
    {
        #region ModelBase

        /// <inheritdoc />
        public override bool Is(ModelBase modelBase, double tolerance = DEFAULT_TOLERANCE)
        {
            return modelBase is IntelligenceRequest other &&
                   string.Equals(Label, other.Label, StringComparison.Ordinal) &&
                   string.Equals(Instructions, other.Instructions, StringComparison.Ordinal) &&
                   string.Equals(Content, other.Content, StringComparison.Ordinal) &&
                   string.Equals(Schema, other.Schema, StringComparison.Ordinal) &&
                   MaximumOutputTokens.Is(other.MaximumOutputTokens) &&
                   string.Equals(ModelId, other.ModelId, StringComparison.Ordinal);
        }

        /// <inheritdoc />
        public override IntelligenceRequest Clone()
        {
            return new IntelligenceRequest
            {
                Label = Label, Instructions = Instructions, Content = Content, Schema = Schema,
                MaximumOutputTokens = MaximumOutputTokens, ModelId = ModelId
            };
        }

        #endregion

        #region Properties

        /// <summary>
        /// A short, safe name of what the request is for (e.g. <c>"planning"</c>): it goes into logs and failures,
        /// so it must never hold content. Optional.
        /// </summary>
        public string? Label { get; set; }

        /// <summary>
        /// The system instructions.
        /// </summary>
        public string Instructions { get; set; } = string.Empty;

        /// <summary>
        /// The user content: the task and any untrusted data.
        /// </summary>
        public string Content { get; set; } = string.Empty;

        /// <summary>
        /// The JSON schema the answer must follow, or empty for free text.
        /// </summary>
        public string Schema { get; set; } = string.Empty;

        /// <summary>
        /// The most output tokens for this request.
        /// </summary>
        public int MaximumOutputTokens { get; set; }

        /// <summary>
        /// A model chosen for this request, or null for the connection's default.
        /// </summary>
        public string? ModelId { get; set; }

        #endregion
    }
}
