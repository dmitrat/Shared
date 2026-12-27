using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using OutWit.Shared.Intelligence.Providers.Model;

namespace OutWit.Shared.Intelligence.Provider.Ollama
{
    /// <summary>
    /// What the server says of one of its models: what it can do, how it thinks, the context it was made for, and whether its
    /// requests are passed on to another service.
    /// </summary>
    internal sealed class ModelOllama
    {
        #region Constants

        private const string TOOLS = "tools";

        private const string VISION = "vision";

        private const string THINKING = "thinking";

        private const string COMPLETION = "completion";

        // How Ollama names the models it runs in its own cloud: "gpt-oss:120b-cloud", "minimax-m2:cloud".
        private const string CLOUD = "cloud";

        private const string LATEST = ":latest";

        // What the server's own API does, whatever the model: no choice of a tool, and no schema beside tools.
        private static readonly IntelligenceCapabilities SERVER = IntelligenceCapabilities.Known(
            (IntelligenceCapability.Conversation, IntelligenceCapabilityState.Supported), (IntelligenceCapability.Streaming, IntelligenceCapabilityState.Supported),
            (IntelligenceCapability.StructuredOutput, IntelligenceCapabilityState.Supported), (IntelligenceCapability.ToolChoice, IntelligenceCapabilityState.Unsupported),
            (IntelligenceCapability.StructuredOutputWithTools, IntelligenceCapabilityState.Unsupported));

        #endregion

        #region Fields

        private readonly IReadOnlyList<string>? m_capabilities;

        private readonly IReadOnlyList<string> m_efforts;

        private readonly bool m_canBeTold;

        private readonly bool m_canBeQuiet;

        #endregion

        #region Constructors

        private ModelOllama(IReadOnlyList<string>? capabilities, IReadOnlyList<string> efforts, bool canBeTold, bool canBeQuiet)
        {
            m_capabilities = capabilities;
            m_efforts = efforts;
            m_canBeTold = canBeTold;
            m_canBeQuiet = canBeQuiet;
        }

        #endregion

        #region Functions

        /// <summary>
        /// Reads what the server says of a model, from its description or from its place in the list.
        /// </summary>
        /// <param name="model">The model's JSON.</param>
        /// <param name="name">The model's name.</param>
        /// <returns>What is known of it.</returns>
        public static ModelOllama Of(JsonElement model, string name)
        {
            var capabilities = model.TryGetProperty("capabilities", out var said) && said.ValueKind == JsonValueKind.Array
                ? said.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.String).Select(item => item.GetString()!).ToList()
                : null;

            // The values a model's thinking may be asked with: true, false, and the names of its efforts. A server before
            // they were said takes true and false.
            var values = model.TryGetProperty("thinking", out var thinking) && thinking.ValueKind == JsonValueKind.Object &&
                         thinking.TryGetProperty("values", out var listed) && listed.ValueKind == JsonValueKind.Array
                ? listed.EnumerateArray().ToList()
                : null;
            return new ModelOllama(capabilities, values?.Where(value => value.ValueKind == JsonValueKind.String).Select(value => value.GetString()!).ToList() ?? [],
                values?.Any(value => value.ValueKind == JsonValueKind.True) ?? true, values?.Any(value => value.ValueKind == JsonValueKind.False) ?? true)
            {
                ContextTokens = ContextOf(model), IsRemote = IsCloud(name) || ConversationWireOllama.String(model, "remote_host") is { Length: > 0 }
            };
        }

        /// <summary>
        /// Whether a model's name says it runs in Ollama's cloud and not on the server.
        /// </summary>
        /// <param name="name">The model's name.</param>
        /// <returns>Whether it does.</returns>
        public static bool IsCloud(string name)
        {
            var tag = Full(name);
            tag = tag.Substring(tag.LastIndexOf(':') + 1);
            return tag.Equals(CLOUD, StringComparison.OrdinalIgnoreCase) || tag.EndsWith("-" + CLOUD, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Whether two names are one model's: one without a tag is its latest.
        /// </summary>
        /// <param name="name">A name.</param>
        /// <param name="other">The other.</param>
        /// <returns>Whether they are.</returns>
        public static bool IsSame(string? name, string other)
        {
            return name is not null && string.Equals(Full(name), Full(other), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Capabilities of a model nothing is known of yet.
        /// </summary>
        /// <returns>What the server does for any model.</returns>
        public static IntelligenceCapabilities Unknown()
        {
            return SERVER.Clone();
        }

        /// <summary>
        /// What the model can do.
        /// </summary>
        /// <returns>The capabilities, as the server reports them.</returns>
        public IntelligenceCapabilities Capabilities()
        {
            if (m_capabilities is null)
                return Unknown();

            // The server puts a message's images before the model whoever speaks, a tool too.
            var capabilities = Said(Said(Said(SERVER, IntelligenceCapability.ToolCalling, TOOLS), IntelligenceCapability.VisionInput, VISION), IntelligenceCapability.ImageToolResults, VISION);
            return m_capabilities.Contains(COMPLETION) ? capabilities : Said(capabilities, IntelligenceCapability.Conversation, COMPLETION);
        }

        /// <summary>
        /// How the model is asked to think: true, false, the name of an effort, or null to leave it to the model. A model
        /// that cannot be quiet is not asked to be: it would think all the same, aloud, in its answer.
        /// </summary>
        /// <param name="reasoning">How much a request wants it to think.</param>
        /// <returns>The value; null for none.</returns>
        public object? Think(IntelligenceReasoning reasoning)
        {
            if (m_capabilities?.Contains(THINKING) != true || reasoning == IntelligenceReasoning.Default)
                return null;

            if (reasoning == IntelligenceReasoning.None)
            {
                if (m_canBeQuiet)
                    return false;

                return m_efforts.FirstOrDefault(effort => effort is "minimal" or "low") is { } least ? least : m_canBeTold ? true : null;
            }

            var wanted = reasoning.ToString().ToLowerInvariant();
            return m_efforts.Contains(wanted) ? wanted : m_canBeTold ? true : null;
        }

        private IntelligenceCapabilities Said(IntelligenceCapabilities capabilities, IntelligenceCapability capability, string name)
        {
            return capabilities.With(capability, m_capabilities!.Contains(name) ? IntelligenceCapabilityState.Supported : IntelligenceCapabilityState.Unsupported,
                IntelligenceCapabilitySource.EndpointReported);
        }

        // A model's own context: in the list among its details, in its description under its architecture's name.
        private static int? ContextOf(JsonElement model)
        {
            if (model.TryGetProperty("details", out var details) && ConversationWireOllama.Count(details, "context_length") is { } listed)
                return listed;

            if (!model.TryGetProperty("model_info", out var info) || ConversationWireOllama.String(info, "general.architecture") is not { } architecture)
                return null;

            return ConversationWireOllama.Count(info, architecture + ".context_length");
        }

        private static string Full(string name)
        {
            return name.LastIndexOf(':') > name.LastIndexOf('/') ? name : name + LATEST;
        }

        #endregion

        #region Properties

        /// <summary>
        /// The context the model was made for, in tokens; null when not said.
        /// </summary>
        public int? ContextTokens { get; private init; }

        /// <summary>
        /// Whether the server passes the model's requests on to another service.
        /// </summary>
        public bool IsRemote { get; private init; }

        #endregion
    }
}
