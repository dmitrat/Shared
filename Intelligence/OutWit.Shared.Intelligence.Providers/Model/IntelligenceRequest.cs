using System;
using OutWit.Common.Abstract;
using OutWit.Common.Values;

namespace OutWit.Shared.Intelligence.Providers.Model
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
                   string.Equals(ModelId, other.ModelId, StringComparison.Ordinal) &&
                   Reasoning == other.Reasoning &&
                   Temperature.Is(other.Temperature) &&
                   Seed == other.Seed;
        }

        /// <inheritdoc />
        public override IntelligenceRequest Clone()
        {
            return new IntelligenceRequest
            {
                Label = Label, Instructions = Instructions, Content = Content, Schema = Schema,
                MaximumOutputTokens = MaximumOutputTokens, ModelId = ModelId, Reasoning = Reasoning, Temperature = Temperature, Seed = Seed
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

        /// <summary>
        /// How much the model may think before it answers; <see cref="IntelligenceReasoning.Default"/> leaves the
        /// provider's choice. Thinking counts against <see cref="MaximumOutputTokens"/>: a model that thinks to the
        /// limit stops with <see cref="IntelligenceStopKind.OutputLimit"/> and no answer, and the same request with
        /// <see cref="IntelligenceReasoning.None"/> is the usual way on.
        /// </summary>
        public IntelligenceReasoning Reasoning { get; set; }

        /// <summary>
        /// The sampling temperature, or null for the service's default. Sent where the service takes one (the
        /// OpenAI-compatible servers); Claude's API takes none and its provider sends none.
        /// </summary>
        public double? Temperature { get; set; }

        /// <summary>
        /// The sampling seed, or null for none. Sent where the service takes one (the OpenAI-compatible servers, among
        /// them Ollama and LM Studio, where a seed with a fixed temperature repeats an answer); Claude's API takes none.
        /// </summary>
        public int? Seed { get; set; }

        #endregion
    }
}
