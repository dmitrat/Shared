using System;
using System.Linq;
using System.Text.Json;
using Anthropic.Models.Messages;
using OutWit.Shared.Intelligence.Providers.Model;

namespace OutWit.Shared.Intelligence.Provider.Anthropic
{
    /// <summary>
    /// Keeps a model's thinking out of the short structured answer's output limit. Thinking tokens count against the
    /// same limit, so a model that thinks by default could spend all of it before the answer. Each model family gets
    /// the lowest setting its documentation accepts; a model not named here keeps its default, which for earlier
    /// models is no thinking.
    /// </summary>
    internal static class ThinkingPolicyAnthropic
    {
        #region Constants

        // Thinking is on by default and turns off only with between_tools.
        private static readonly string[] BETWEEN_TOOLS = ["claude-sonnet-5-5"];

        // Thinking is on by default and turns off with disabled at the default effort.
        private static readonly string[] DISABLED = ["claude-sonnet-5", "claude-opus-5", "claude-haiku-5-5"];

        // Thinking is always on; effort is the only control, and low keeps it short.
        private static readonly string[] LOW_EFFORT =
        [
            "claude-opus-5-5", "claude-opus-5-6", "claude-sonnet-5-6", "claude-fable-5", "claude-fable-5-1", "claude-fable-5-2",
            "claude-mythos-5", "claude-mythos-5-1", "claude-mythos-5-2"
        ];

        // No forced choice of a tool, whatever the thinking; every other model takes one.
        private static readonly string[] FREE_CHOICE =
        [
            "claude-opus-5-5", "claude-opus-5-6", "claude-sonnet-5-5", "claude-sonnet-5-6", "claude-fable-5-1", "claude-fable-5-2",
            "claude-mythos-5-1", "claude-mythos-5-2"
        ];

        // The models that read a message of the application inside the conversation as the application's.
        private static readonly string[] HOST_MESSAGES =
        [
            "claude-opus-4-8", "claude-opus-5", "claude-opus-5-5", "claude-opus-5-6", "claude-sonnet-5-5", "claude-sonnet-5-6", "claude-haiku-5-5",
            "claude-fable-5", "claude-fable-5-1", "claude-fable-5-2", "claude-mythos-5", "claude-mythos-5-1", "claude-mythos-5-2"
        ];

        // The models whose service sums up a conversation itself and signs what it wrote.
        private static readonly string[] COMPACTION =
        [
            "claude-sonnet-4-6", "claude-opus-4-6", "claude-opus-4-7", "claude-opus-4-8", "claude-opus-5", "claude-opus-5-5", "claude-opus-5-6",
            "claude-sonnet-5", "claude-sonnet-5-5", "claude-sonnet-5-6", "claude-haiku-5-5", "claude-fable-5", "claude-fable-5-1", "claude-fable-5-2",
            "claude-mythos-preview", "claude-mythos-5", "claude-mythos-5-1", "claude-mythos-5-2"
        ];

        // The models that search among the tools they are not told of at once: all that sum up, and two before them.
        private static readonly string[] TOOL_SEARCH = [.. COMPACTION, "claude-haiku-4-5", "claude-opus-4-5"];

        // The thinking the service would not take back is dropped, and the request answered without it.
        private static readonly JsonElement DROPPING =
            JsonDocument.Parse("""{"type":"adaptive","block_binding":{"prefix_mismatch_behavior":"drop_block"}}""").RootElement.Clone();

        /// <summary>
        /// The beta that lets a request say what becomes of thinking bound to another conversation.
        /// </summary>
        internal const string BINDING_BETA = "thinking-binding-controls-2026-08-01";

        /// <summary>
        /// The beta that sums up a conversation, needed again by every request that gives the summary back.
        /// </summary>
        internal const string COMPACTION_BETA = "compact-2026-09-04";

        private const int SNAPSHOT_DATE_LENGTH = 8;

        #endregion

        #region Functions

        /// <summary>
        /// Gives the request the thinking setting that suits its model, or the effort the caller asked for. A caller's
        /// low, medium or high is Claude's effort of that name, the model's own thinking left as it is; none and
        /// default are this policy's least thinking (Claude's latest models cannot turn it off altogether).
        /// </summary>
        /// <param name="parameters">The request without a thinking setting.</param>
        /// <param name="model">The model the request is sent to.</param>
        /// <param name="reasoning">What the caller asked for.</param>
        /// <returns>The request, with its thinking or effort set when its model needs it.</returns>
        internal static MessageCreateParams Apply(MessageCreateParams parameters, string model, IntelligenceReasoning reasoning = IntelligenceReasoning.Default)
        {
            var effort = reasoning switch
            {
                IntelligenceReasoning.Low => Effort.Low,
                IntelligenceReasoning.Medium => Effort.Medium,
                IntelligenceReasoning.High => Effort.High,
                _ => (Effort?)null
            };
            if (effort is { } asked)
                return parameters with { OutputConfig = new OutputConfig { Format = parameters.OutputConfig?.Format, Effort = asked } };
            if (Matches(model, BETWEEN_TOOLS))
                return parameters with { Thinking = new ThinkingConfigBetweenTools() };
            if (Matches(model, DISABLED))
                return parameters with { Thinking = new ThinkingConfigDisabled() };
            if (Matches(model, LOW_EFFORT))
                return parameters with { OutputConfig = new OutputConfig { Format = parameters.OutputConfig?.Format, Effort = Effort.Low } };
            return parameters;
        }

        /// <summary>
        /// Whether a model may be told that it must call a tool, or which: its latest generation refuses that.
        /// </summary>
        /// <param name="model">The model the request is sent to.</param>
        /// <returns>True when it may.</returns>
        internal static bool TakesForcedChoice(string model)
        {
            return !Matches(model, FREE_CHOICE);
        }

        /// <summary>
        /// Whether a model takes the application's words as a message of their own inside the conversation.
        /// </summary>
        /// <param name="model">The model the request is sent to.</param>
        /// <returns>True when it does; the words go beside the person's otherwise, saying whose they are.</returns>
        internal static bool TakesHostMessages(string model)
        {
            return Matches(model, HOST_MESSAGES);
        }

        /// <summary>
        /// Whether a model's service sums up a conversation itself, and takes its summary back.
        /// </summary>
        /// <param name="model">The model the request is sent to.</param>
        /// <returns>True when it does; a summary goes to any other as text.</returns>
        internal static bool TakesCompaction(string model)
        {
            return Matches(model, COMPACTION);
        }

        /// <summary>
        /// Whether a model searches among deferred tools itself.
        /// </summary>
        /// <param name="model">The model the request is sent to.</param>
        /// <returns>True when it does; any other is told of every tool at once.</returns>
        internal static bool TakesToolSearch(string model)
        {
            return Matches(model, TOOL_SEARCH);
        }

        /// <summary>
        /// The request asking the service to drop the thinking it would not take back, for a request whose model may think;
        /// it goes with <see cref="BINDING_BETA"/>. A request that turned thinking off cannot ask that.
        /// </summary>
        /// <param name="parameters">The request the service refused.</param>
        /// <returns>The request to send in its place; null when it turned thinking off.</returns>
        internal static MessageCreateParams? Dropping(MessageCreateParams parameters)
        {
            return parameters.Thinking is null ? parameters with { Thinking = new ThinkingConfigParam(DROPPING) } : null;
        }

        // A family's own identifier or its dated snapshot, never a later model that shares the prefix:
        // claude-opus-5-5 is not a snapshot of claude-opus-5.
        private static bool Matches(string model, string[] families)
        {
            return families.Any(family => model == family ||
                model.Length == family.Length + 1 + SNAPSHOT_DATE_LENGTH && model.StartsWith(family + "-", StringComparison.Ordinal) &&
                model.Substring(family.Length + 1).All(char.IsAsciiDigit));
        }

        #endregion
    }
}
