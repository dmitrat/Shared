using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using OutWit.Shared.Intelligence.Providers;
using OutWit.Shared.Intelligence.Providers.Model;
using OutWit.Shared.Intelligence.Providers.Utils;

namespace OutWit.Shared.Intelligence.Provider.Anthropic
{
    /// <summary>
    /// Turns the Messages API's stream events into the provider-neutral events: text as it comes, each tool use begun,
    /// its input gathered fragment by fragment and ended with its block, the thinking kept whole for the next turn with
    /// the place it stood, the tokens, and the end. One reader serves one stream.
    /// </summary>
    internal sealed class StreamReaderAnthropic
    {
        #region Constants

        private const string INPUT = "input";

        #endregion

        #region Fields

        private readonly IntelligenceStreamAssembler m_assembler;

        // The blocks of the answer by their index: a tool use's id and the input it began with, or a thinking block being
        // gathered (its text and signature as they come, put into the block when it ends).
        private readonly Dictionary<int, string> m_uses = new();
        private readonly Dictionary<int, string> m_inputs = new();
        private readonly HashSet<int> m_streamedInputs = [];
        private readonly Dictionary<int, JsonObject> m_thinking = new();
        private readonly Dictionary<(int Index, string Member), StringBuilder> m_fragments = new();
        private readonly Dictionary<int, int> m_places = new();
        private readonly JsonArray m_kept = [];

        private string m_model = string.Empty;
        private string? m_stop;

        #endregion

        #region Constructors

        public StreamReaderAnthropic(IntelligenceStreamAssembler assembler)
        {
            m_assembler = assembler;
        }

        #endregion

        #region Functions

        /// <summary>
        /// The events one stream event makes; the last of the stream ends with Completed.
        /// </summary>
        public List<IntelligenceStreamEvent> Read(JsonElement json)
        {
            var events = new List<IntelligenceStreamEvent>();
            var index = json.TryGetProperty("index", out var at) && at.TryGetInt32(out var number) ? number : -1;
            switch (ConversationWireAnthropic.String(json, "type"))
            {
                case "message_start":
                    if (json.TryGetProperty("message", out var message))
                    {
                        m_model = ConversationWireAnthropic.String(message, "model") ?? m_model;
                        if (Usage(message) is { } started)
                            events.Add(m_assembler.Usage(started));
                    }
                    break;

                case "content_block_start":
                    Start(events, index, json.GetProperty("content_block"));
                    break;

                case "content_block_delta":
                    Delta(events, index, json.GetProperty("delta"));
                    break;

                case "content_block_stop":
                    if (m_uses.TryGetValue(index, out var id))
                    {
                        // A tool use whose input came whole at its start, with no fragment after, has that input.
                        if (!m_streamedInputs.Contains(index) && m_inputs.Remove(index, out var input))
                            Add(events, m_assembler.Arguments(id, input));

                        if (m_assembler.CallEnded(id) is { } completed)
                            events.Add(completed);
                    }

                    if (m_thinking.Remove(index, out var thinking) && m_places.Remove(index, out var place))
                    {
                        Gathered(index, "thinking", thinking);
                        Gathered(index, "signature", thinking);
                        if (m_fragments.Remove((index, INPUT), out var words) && IntelligenceConversationCheck.IsWholeArguments(words.ToString()))
                            thinking[INPUT] = JsonNode.Parse(words.ToString());
                        m_kept.Add(ConversationWireAnthropic.Kept(place, thinking));
                    }
                    break;

                case "message_delta":
                    if (json.TryGetProperty("delta", out var delta))
                        m_stop = ConversationWireAnthropic.String(delta, "stop_reason") ?? m_stop;
                    if (Usage(json) is { } counted)
                        events.Add(m_assembler.Usage(counted));
                    break;

                case "message_stop":
                    events.AddRange(m_assembler.EndCalls());
                    var continuation = m_kept.Count == 0 ? null : m_kept.ToJsonString();
                    var answered = m_assembler.Completed(ConversationWireAnthropic.StopOf(m_stop), m_model, continuation, IntelligenceProviderAnthropic.PROVIDER_KEY);

                    // An answer that broke off keeps no thinking: a part it stood beside may be missing.
                    if (answered.Response is { Stop: IntelligenceConversationStopKind.Incomplete } cut)
                    {
                        cut.Message.Continuation = null;
                        cut.Message.ContinuationProvider = null;
                    }

                    events.Add(answered);
                    break;
            }

            return events;
        }

        private void Start(List<IntelligenceStreamEvent> events, int index, JsonElement block)
        {
            switch (ConversationWireAnthropic.String(block, "type"))
            {
                case "text":
                    // Two texts in a row stay two parts, as they came: joined, they would go back as another message.
                    m_assembler.Break();
                    Add(events, m_assembler.Text(ConversationWireAnthropic.String(block, "text")));
                    break;

                case "tool_use":
                    // An id another block of the answer has is replaced: two calls never merge.
                    var id = ConversationWireAnthropic.String(block, "id") is { Length: > 0 } given && !m_uses.ContainsValue(given) ? given : $"toolu_{index}_{Guid.NewGuid():N}";
                    m_uses[index] = id;
                    if (block.TryGetProperty("input", out var input) && input.ValueKind == JsonValueKind.Object && input.EnumerateObject().Any())
                        m_inputs[index] = input.GetRawText();

                    Add(events, m_assembler.CallStarted(id, ConversationWireAnthropic.String(block, "name") ?? string.Empty));
                    break;

                case "compaction" when ConversationWireAnthropic.String(block, "content") is { Length: > 0 } summary:
                    // It comes whole, with no fragment after.
                    m_kept.Add(ConversationWireAnthropic.Kept(m_assembler.Break(), JsonNode.Parse(block.GetRawText())));
                    Add(events, m_assembler.Text(summary));
                    break;

                case ToolSearchAnthropic.RESULT:
                    m_kept.Add(ConversationWireAnthropic.Kept(m_assembler.Break(), JsonNode.Parse(block.GetRawText())));
                    break;

                case "thinking" or "redacted_thinking" or ToolSearchAnthropic.USE:
                    // Text after a thinking block is a part of its own, so the block goes back between the two.
                    if (JsonNode.Parse(block.GetRawText()) is JsonObject thinking)
                    {
                        m_thinking[index] = thinking;
                        m_places[index] = m_assembler.Break();
                    }

                    break;
            }
        }

        private void Delta(List<IntelligenceStreamEvent> events, int index, JsonElement delta)
        {
            switch (ConversationWireAnthropic.String(delta, "type"))
            {
                case "text_delta":
                    Add(events, m_assembler.Text(ConversationWireAnthropic.String(delta, "text")));
                    break;

                case "input_json_delta":
                    if (m_uses.TryGetValue(index, out var id))
                    {
                        m_streamedInputs.Add(index);
                        Add(events, m_assembler.Arguments(id, ConversationWireAnthropic.String(delta, "partial_json")));
                    }
                    else if (m_thinking.ContainsKey(index))
                    {
                        // The words of Claude's own search among the tools.
                        if (!m_fragments.TryGetValue((index, INPUT), out var words))
                            m_fragments[(index, INPUT)] = words = new StringBuilder();

                        words.Append(ConversationWireAnthropic.String(delta, "partial_json"));
                    }
                    break;

                case "thinking_delta":
                    Append(index, "thinking", ConversationWireAnthropic.String(delta, "thinking"));
                    break;

                case "signature_delta":
                    Append(index, "signature", ConversationWireAnthropic.String(delta, "signature"));
                    break;
            }
        }

        // A thinking block is given back whole: its text and its signature, gathered from their fragments, each once.
        private void Append(int index, string member, string? fragment)
        {
            if (fragment is null || !m_thinking.TryGetValue(index, out var block))
                return;

            if (!m_fragments.TryGetValue((index, member), out var text))
            {
                text = new StringBuilder(block[member]?.GetValue<string>() ?? string.Empty);
                m_fragments[(index, member)] = text;
            }

            text.Append(fragment);
        }

        private void Gathered(int index, string member, JsonObject block)
        {
            if (m_fragments.Remove((index, member), out var text))
                block[member] = text.ToString();
        }

        private static IntelligenceUsage? Usage(JsonElement holder)
        {
            if (!holder.TryGetProperty("usage", out var usage) || usage.ValueKind != JsonValueKind.Object)
                return null;

            // Every input token, those read from the cache and those written to it included, as every provider counts them.
            var read = Count(usage, "cache_read_input_tokens");
            var written = Count(usage, "cache_creation_input_tokens");
            var input = Count(usage, "input_tokens") is { } fresh ? (int?)Math.Min((long)fresh + (read ?? 0) + (written ?? 0), int.MaxValue) : null;
            var spent = ConversationWireAnthropic.Compacted(usage);
            return new IntelligenceUsage
            {
                InputTokens = input is { } asked ? (int)Math.Min(asked + spent.Input, int.MaxValue) : null,
                OutputTokens = Count(usage, "output_tokens") is { } answered ? (int)Math.Min(answered + spent.Output, int.MaxValue) : null, CachedInputTokens = read,
                CacheWriteInputTokens = written, ReasoningTokens = ConversationWireAnthropic.Thought(usage)
            };
        }

        private static int? Count(JsonElement usage, string name)
        {
            return usage.TryGetProperty(name, out var count) && count.ValueKind == JsonValueKind.Number && count.TryGetInt32(out var tokens) && tokens >= 0 ? tokens : null;
        }

        private static void Add(List<IntelligenceStreamEvent> events, IntelligenceStreamEvent? item)
        {
            if (item is not null)
                events.Add(item);
        }

        #endregion

        #region Properties

        /// <summary>
        /// Whether the stream's end was read.
        /// </summary>
        public bool IsEnded => m_assembler.IsEnded;

        #endregion
    }
}
