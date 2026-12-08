using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using OutWit.Shared.Intelligence.Providers;

namespace OutWit.Shared.Intelligence.Provider.Anthropic
{
    /// <summary>
    /// Turns the Messages API's stream events into the provider-neutral events: text as it comes, each tool use begun,
    /// its input gathered fragment by fragment and ended with its block, the thinking kept whole for the next turn,
    /// the tokens, and the end. One reader serves one stream.
    /// </summary>
    internal sealed class AnthropicStreamReader
    {
        #region Fields

        private readonly IntelligenceStreamAssembler m_assembler;

        // The blocks of the answer by their index: a tool use's id, or a thinking block being gathered.
        private readonly Dictionary<int, string> m_uses = new();
        private readonly Dictionary<int, JsonObject> m_thinking = new();
        private readonly JsonArray m_kept = [];

        private string m_model = string.Empty;
        private string? m_stop;

        #endregion

        #region Constructors

        public AnthropicStreamReader(IntelligenceStreamAssembler assembler)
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
            switch (AnthropicConversationWire.String(json, "type"))
            {
                case "message_start":
                    if (json.TryGetProperty("message", out var message))
                    {
                        m_model = AnthropicConversationWire.String(message, "model") ?? m_model;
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
                    if (m_uses.TryGetValue(index, out var id) && m_assembler.CallEnded(id) is { } completed)
                        events.Add(completed);

                    if (m_thinking.Remove(index, out var thinking))
                        m_kept.Add(thinking);
                    break;

                case "message_delta":
                    if (json.TryGetProperty("delta", out var delta))
                        m_stop = AnthropicConversationWire.String(delta, "stop_reason") ?? m_stop;
                    if (Usage(json) is { } counted)
                        events.Add(m_assembler.Usage(counted));
                    break;

                case "message_stop":
                    events.AddRange(m_assembler.EndCalls());
                    var continuation = m_kept.Count == 0 ? null : m_kept.ToJsonString();
                    events.Add(m_assembler.Completed(AnthropicConversationWire.StopOf(m_stop), m_model, continuation, IntelligenceProviderAnthropic.PROVIDER_KEY));
                    break;
            }

            return events;
        }

        private void Start(List<IntelligenceStreamEvent> events, int index, JsonElement block)
        {
            switch (AnthropicConversationWire.String(block, "type"))
            {
                case "text":
                    Add(events, m_assembler.Text(AnthropicConversationWire.String(block, "text")));
                    break;

                case "tool_use":
                    var id = AnthropicConversationWire.String(block, "id") ?? $"toolu_{index}";
                    m_uses[index] = id;
                    Add(events, m_assembler.CallStarted(id, AnthropicConversationWire.String(block, "name") ?? string.Empty));
                    break;

                case "thinking" or "redacted_thinking":
                    m_thinking[index] = JsonNode.Parse(block.GetRawText())!.AsObject();
                    break;
            }
        }

        private void Delta(List<IntelligenceStreamEvent> events, int index, JsonElement delta)
        {
            switch (AnthropicConversationWire.String(delta, "type"))
            {
                case "text_delta":
                    Add(events, m_assembler.Text(AnthropicConversationWire.String(delta, "text")));
                    break;

                case "input_json_delta":
                    if (m_uses.TryGetValue(index, out var id))
                        Add(events, m_assembler.Arguments(id, AnthropicConversationWire.String(delta, "partial_json")));
                    break;

                case "thinking_delta":
                    Append(index, "thinking", AnthropicConversationWire.String(delta, "thinking"));
                    break;

                case "signature_delta":
                    Append(index, "signature", AnthropicConversationWire.String(delta, "signature"));
                    break;
            }
        }

        // A thinking block is given back whole: its text and its signature, gathered from their fragments.
        private void Append(int index, string member, string? fragment)
        {
            if (fragment is null || !m_thinking.TryGetValue(index, out var block))
                return;

            var text = new StringBuilder(block[member]?.GetValue<string>() ?? string.Empty).Append(fragment);
            block[member] = text.ToString();
        }

        private static IntelligenceUsage? Usage(JsonElement holder)
        {
            if (!holder.TryGetProperty("usage", out var usage) || usage.ValueKind != JsonValueKind.Object)
                return null;

            return new IntelligenceUsage
            {
                InputTokens = Count(usage, "input_tokens"), OutputTokens = Count(usage, "output_tokens"), CachedInputTokens = Count(usage, "cache_read_input_tokens")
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
