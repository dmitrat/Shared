using System.Linq;
using System.Text.Json;
using Anthropic.Models.Models;
using OutWit.Shared.Intelligence.Providers.Model;

namespace OutWit.Shared.Intelligence.Provider.Anthropic
{
    /// <summary>
    /// What Claude's Models API says of a model, in this boundary's words. What it does not say (a gateway may leave its
    /// capabilities out) is told as the provider knows it of every model of its family, or not at all.
    /// </summary>
    internal static class ModelsAnthropic
    {
        #region Constants

        private const string CAPABILITIES = "capabilities";

        private const string IMAGE_INPUT = "image_input";

        private const string STRUCTURED_OUTPUTS = "structured_outputs";

        private const string SUPPORTED = "supported";

        #endregion

        #region Functions

        /// <summary>
        /// A model of the service.
        /// </summary>
        /// <param name="model">What the service says of it.</param>
        /// <returns>The model.</returns>
        public static IntelligenceModelInfo Info(ModelInfo model)
        {
            var id = Text(model, "id") ?? string.Empty;
            var capabilities = Capabilities(id);
            capabilities = Told(capabilities, model, IMAGE_INPUT, IntelligenceCapability.VisionInput);
            capabilities = Told(capabilities, model, IMAGE_INPUT, IntelligenceCapability.ImageToolResults);
            capabilities = Told(capabilities, model, STRUCTURED_OUTPUTS, IntelligenceCapability.StructuredOutput);
            return new IntelligenceModelInfo
            {
                Id = id, DisplayName = Text(model, "display_name") is { Length: > 0 } name ? name : id, ContextTokens = Count(model, "max_input_tokens"),
                MaximumOutputTokens = Count(model, "max_tokens"), Capabilities = capabilities
            };
        }

        /// <summary>
        /// What a model of Claude is known to do in a conversation.
        /// </summary>
        /// <param name="model">The model's id.</param>
        /// <returns>The capabilities.</returns>
        public static IntelligenceCapabilities Capabilities(string model)
        {
            // The latest models take no forced choice of a tool.
            var choice = ThinkingPolicyAnthropic.TakesForcedChoice(model) ? IntelligenceCapabilityState.Supported : IntelligenceCapabilityState.Unsupported;
            return IntelligenceCapabilities.Known(
                (IntelligenceCapability.Conversation, IntelligenceCapabilityState.Supported), (IntelligenceCapability.Streaming, IntelligenceCapabilityState.Supported),
                (IntelligenceCapability.ToolCalling, IntelligenceCapabilityState.Supported), (IntelligenceCapability.ParallelToolCalls, IntelligenceCapabilityState.Supported),
                (IntelligenceCapability.ToolChoice, choice), (IntelligenceCapability.StructuredOutput, IntelligenceCapabilityState.Supported),
                (IntelligenceCapability.StructuredOutputWithTools, IntelligenceCapabilityState.Unsupported), (IntelligenceCapability.VisionInput, IntelligenceCapabilityState.Supported),
                (IntelligenceCapability.ImageToolResults, IntelligenceCapabilityState.Supported),
                (IntelligenceCapability.Compaction, ThinkingPolicyAnthropic.TakesCompaction(model) ? IntelligenceCapabilityState.Supported : IntelligenceCapabilityState.Unsupported),
                (IntelligenceCapability.DeferredTools, ThinkingPolicyAnthropic.TakesToolSearch(model) ? IntelligenceCapabilityState.Supported : IntelligenceCapabilityState.Unsupported));
        }

        private static IntelligenceCapabilities Told(IntelligenceCapabilities capabilities, ModelInfo model, string name, IntelligenceCapability capability)
        {
            if (!model.RawData.TryGetValue(CAPABILITIES, out var all) || all.ValueKind != JsonValueKind.Object || !all.TryGetProperty(name, out var one) ||
                one.ValueKind != JsonValueKind.Object || !one.TryGetProperty(SUPPORTED, out var supported) || supported.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                return capabilities;

            return capabilities.With(capability, supported.GetBoolean() ? IntelligenceCapabilityState.Supported : IntelligenceCapabilityState.Unsupported,
                IntelligenceCapabilitySource.EndpointReported);
        }

        private static string? Text(ModelInfo model, string name)
        {
            return model.RawData.TryGetValue(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        }

        private static int? Count(ModelInfo model, string name)
        {
            return model.RawData.TryGetValue(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var count) && count > 0 ? count : null;
        }

        #endregion
    }
}
