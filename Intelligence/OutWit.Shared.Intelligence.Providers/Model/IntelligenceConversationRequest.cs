using System;
using System.Collections.Generic;
using System.Linq;
using OutWit.Common.Abstract;
using OutWit.Common.Values;

namespace OutWit.Shared.Intelligence.Providers.Model
{
    /// <summary>
    /// One turn of a conversation asked of a model: the instructions, the messages so far, the tools it may call, and
    /// the limits of its answer. Only the instructions instruct: no message, tool answer or continuation becomes one.
    /// </summary>
    public sealed class IntelligenceConversationRequest : ModelBase
    {
        #region ModelBase

        /// <inheritdoc />
        public override bool Is(ModelBase modelBase, double tolerance = DEFAULT_TOLERANCE)
        {
            return modelBase is IntelligenceConversationRequest other &&
                   string.Equals(Label, other.Label, StringComparison.Ordinal) && string.Equals(Instructions, other.Instructions, StringComparison.Ordinal) &&
                   Messages.Count == other.Messages.Count && Messages.Zip(other.Messages).All(pair => pair.First.Is(pair.Second, tolerance)) &&
                   Tools.Count == other.Tools.Count && Tools.Zip(other.Tools).All(pair => pair.First.Is(pair.Second, tolerance)) &&
                   ToolChoice.Is(other.ToolChoice) && MaximumOutputTokens == other.MaximumOutputTokens &&
                   string.Equals(ModelId, other.ModelId, StringComparison.Ordinal) && Reasoning == other.Reasoning &&
                   Temperature.Is(other.Temperature, tolerance) && Seed == other.Seed &&
                   string.Equals(AnswerSchema, other.AnswerSchema, StringComparison.Ordinal) && string.Equals(CorrelationId, other.CorrelationId, StringComparison.Ordinal) &&
                   IsCompaction == other.IsCompaction && string.Equals(CompactionInstructions, other.CompactionInstructions, StringComparison.Ordinal);
        }

        /// <inheritdoc />
        public override IntelligenceConversationRequest Clone()
        {
            return new IntelligenceConversationRequest
            {
                Label = Label, Instructions = Instructions, Messages = Messages.Select(message => message.Clone()).ToList(),
                Tools = Tools.Select(tool => tool.Clone()).ToList(), ToolChoice = ToolChoice.Clone(), MaximumOutputTokens = MaximumOutputTokens,
                ModelId = ModelId, Reasoning = Reasoning, Temperature = Temperature, Seed = Seed, AnswerSchema = AnswerSchema, CorrelationId = CorrelationId,
                IsCompaction = IsCompaction, CompactionInstructions = CompactionInstructions
            };
        }

        #endregion

        #region Properties

        /// <summary>A safe name of the request for logs; never its content.</summary>
        public string? Label { get; set; }

        /// <summary>The instructions: the host's, trusted.</summary>
        public string Instructions { get; set; } = string.Empty;

        /// <summary>The messages so far, in order.</summary>
        public IReadOnlyList<IntelligenceMessage> Messages { get; set; } = [];

        /// <summary>The tools the model may call.</summary>
        public IReadOnlyList<IntelligenceToolDeclaration> Tools { get; set; } = [];

        /// <summary>Whether and which tool the model may or must call.</summary>
        public IntelligenceToolChoice ToolChoice { get; set; } = IntelligenceToolChoice.AUTO;

        /// <summary>The most tokens the answer may take.</summary>
        public int MaximumOutputTokens { get; set; }

        /// <summary>The model; null for the connection's.</summary>
        public string? ModelId { get; set; }

        /// <summary>How much the model may think.</summary>
        public IntelligenceReasoning Reasoning { get; set; }

        /// <summary>The temperature, where the service takes one.</summary>
        public double? Temperature { get; set; }

        /// <summary>The seed, where the service takes one.</summary>
        public int? Seed { get; set; }

        /// <summary>The JSON schema of the final answer; null for free text.</summary>
        public string? AnswerSchema { get; set; }

        /// <summary>
        /// Whether the service is asked for a summary of the messages instead of an answer: its text comes as the answer's, and
        /// what the service wants back in the messages' place as the answer's continuation. For an endpoint that has
        /// <see cref="IntelligenceCapability.Compaction"/>; every other refuses it. The messages may end with the model's.
        /// </summary>
        public bool IsCompaction { get; set; }

        /// <summary>What the summary is to keep, in the place of the service's own words for it; null leaves it to the service.</summary>
        public string? CompactionInstructions { get; set; }

        /// <summary>The host's id of the request, for its stream events and its logs.</summary>
        public string CorrelationId { get; set; } = Guid.NewGuid().ToString("N");

        #endregion
    }
}
