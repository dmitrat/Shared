using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Anthropic.Models.Messages;
using OutWit.Shared.Intelligence.Providers.Exceptions;
using OutWit.Shared.Intelligence.Providers.Model;
using OutWit.Shared.Intelligence.Providers.Utils;

namespace OutWit.Shared.Intelligence.Provider.Anthropic
{
    /// <summary>
    /// A conversation in the Messages API's words, built as the API's own JSON and handed to the SDK: a person's text
    /// and images, the model's thinking (given back where it stood, as it came), text and tool uses, each tool's answer
    /// as a tool result naming its use; the tools and the choice of them; and the answer read back into the
    /// provider-neutral response. A person's message after the tools' answers joins them in one user turn, and an empty
    /// text is not sent.
    /// </summary>
    internal static class ConversationWireAnthropic
    {
        #region Constants

        // A thinking block kept for the next turn: where it stood among the message's parts, and the block itself.
        private const string AT = "at";

        private const string BLOCK = "block";

        private const string CONTENT = "content";

        // The service's summary of the messages before it: its text, signed. It goes back as it came, first of all.
        private const string COMPACTION = "compaction";

        // What asks the service to keep all that comes before it, and it, for a next request that begins the same.
        private const string CACHE_CONTROL = "cache_control";

        // The person's turns marked so: the last one, for the next request to find, and the one before it, which the last
        // request marked. The service looks back for what it kept no further than twenty blocks, and one round of many
        // calls adds more.
        private const int MARKED_TURNS = 2;

        #endregion

        #region Functions

        /// <summary>
        /// The request's parameters.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <param name="model">The model it goes to.</param>
        /// <param name="isCached">Whether the service is asked to keep what the next request begins with.</param>
        /// <returns>The parameters.</returns>
        /// <exception cref="IntelligenceCapabilityException">A final schema with tools, or a summary of a model that makes none.</exception>
        public static MessageCreateParams Parameters(IntelligenceConversationRequest request, string model, bool isCached)
        {
            if (!string.IsNullOrWhiteSpace(request.AnswerSchema) && request.Tools.Count > 0)
                throw new IntelligenceCapabilityException(request.Label, IntelligenceCapability.StructuredOutputWithTools);

            // The latest models take no forced choice of a tool: only auto and none.
            var choice = request.ToolChoice ?? IntelligenceToolChoice.AUTO;
            if (choice.Kind is IntelligenceToolChoiceKind.Required or IntelligenceToolChoiceKind.Specific && !ThinkingPolicyAnthropic.TakesForcedChoice(model))
                throw new IntelligenceCapabilityException(request.Label, IntelligenceCapability.ToolChoice);

            if (request.IsCompaction && !ThinkingPolicyAnthropic.TakesCompaction(model))
                throw new IntelligenceCapabilityException(request.Label, IntelligenceCapability.Compaction);

            var summary = Summary(request, model);
            var turns = Turns(summary is null ? request.Messages : request.Messages.Skip(1).ToList(), ThinkingPolicyAnthropic.TakesHostMessages(model));
            ToolSearchAnthropic.Settle(turns, request, model);
            var tools = ToolSearchAnthropic.Tools(request, model, out var lastTold);
            var hasInstructions = !string.IsNullOrEmpty(request.Instructions);
            if (isCached)
            {
                // The service reads the tools, then the instructions, then the messages: a mark on the instructions keeps the
                // tools too.
                if (!hasInstructions)
                    Mark(lastTold);

                foreach (var turn in turns.Where(turn => turn["role"]?.GetValue<string>() == "user").TakeLast(MARKED_TURNS))
                    Mark((turn[CONTENT] as JsonArray)?.LastOrDefault() as JsonObject);

                Mark(summary);
            }

            if (summary is not null)
                turns.Insert(0, new JsonObject { ["role"] = "assistant", [CONTENT] = new JsonArray(summary) });

            var parameters = new MessageCreateParams
            {
                Model = model, MaxTokens = request.MaximumOutputTokens, Messages = turns.Select(turn => new MessageParam(Element(turn))).ToList()
            };
            if (hasInstructions)
                parameters = parameters with
                {
                    System = isCached ? new List<TextBlockParam> { new() { Text = request.Instructions, CacheControl = new CacheControlEphemeral() } } : request.Instructions
                };

            if (tools.Count > 0)
                parameters = parameters with { Tools = tools.Select(tool => new ToolUnion(Element(tool))).ToList(), ToolChoice = new ToolChoice(Element(Choice(choice))) };

            if (!string.IsNullOrWhiteSpace(request.AnswerSchema))
                parameters = parameters with { OutputConfig = new OutputConfig { Format = new JsonOutputFormat { Schema = IntelligenceProviderAnthropic.Schema(request.AnswerSchema) } } };

            // Claude's API takes no sampling parameters: the request's temperature and seed are not sent.
            parameters = ThinkingPolicyAnthropic.Apply(parameters, model, request.Reasoning);
            if (!request.IsCompaction)
                return parameters;

            var asked = new JsonObject { ["type"] = "summarize" };
            if (!string.IsNullOrWhiteSpace(request.CompactionInstructions))
                asked["instructions"] = request.CompactionInstructions;

            // The SDK has no member for it yet.
            var body = parameters.RawBodyData.ToDictionary(pair => pair.Key, pair => pair.Value);
            body[COMPACTION] = Element(asked);
            return MessageCreateParams.FromRawUnchecked(parameters.RawHeaderData, parameters.RawQueryData, body);
        }

        /// <summary>
        /// The betas a request needs.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <param name="model">The model it goes to.</param>
        /// <returns>Their names; none for most.</returns>
        public static IReadOnlyList<string> Betas(IntelligenceConversationRequest request, string model)
        {
            return request.IsCompaction || Summary(request, model) is not null ? [ThinkingPolicyAnthropic.COMPACTION_BETA] : [];
        }

        /// <summary>
        /// A request without what its messages carry for Claude, its thinking and the summary it signed: the words and the calls
        /// stay, and a summary goes as text.
        /// </summary>
        public static IntelligenceConversationRequest WithoutThinking(IntelligenceConversationRequest request)
        {
            var bare = request.Clone();
            foreach (var message in bare.Messages)
                message.Continuation = null;

            return bare;
        }

        /// <summary>
        /// The response read from a whole answer.
        /// </summary>
        public static IntelligenceConversationResponse Response(Message message)
        {
            var parts = new List<IntelligencePart>();
            var thinking = new JsonArray();
            var isBroken = false;
            foreach (var block in message.Content)
            {
                var json = block.Json;
                switch (String(json, "type"))
                {
                    case "text":
                        parts.Add(new IntelligenceTextPart(String(json, "text") ?? string.Empty));
                        break;

                    case "tool_use":
                        var input = json.TryGetProperty("input", out var given) ? given.GetRawText() : "{}";
                        if (IntelligenceConversationCheck.IsWholeArguments(input))
                            parts.Add(new IntelligenceToolCallPart(String(json, "id") ?? string.Empty, String(json, "name") ?? string.Empty, input));
                        else
                            isBroken = true;
                        break;

                    case "thinking" or "redacted_thinking":
                        thinking.Add(Kept(parts.Count, JsonNode.Parse(json.GetRawText())));
                        break;

                    case ToolSearchAnthropic.USE or ToolSearchAnthropic.RESULT:
                        thinking.Add(Kept(parts.Count, JsonNode.Parse(json.GetRawText())));
                        break;

                    case COMPACTION when String(json, CONTENT) is { Length: > 0 } summary:
                        thinking.Add(Kept(parts.Count, JsonNode.Parse(json.GetRawText())));
                        parts.Add(new IntelligenceTextPart(summary));
                        break;
                }
            }

            var stop = isBroken ? IntelligenceConversationStopKind.Incomplete : StopOf(message.StopReason?.Raw());
            var usage = message.Usage;
            var spent = Compacted(message.RawData.TryGetValue("usage", out var counts) ? counts : default);
            return new IntelligenceConversationResponse
            {
                Message = Assistant(parts, stop == IntelligenceConversationStopKind.Incomplete ? [] : thinking),
                Stop = stop,
                ModelId = message.Model.Raw() ?? string.Empty,
                Usage = new IntelligenceUsage
                {
                    InputTokens = Tokens(usage.InputTokens + (usage.CacheReadInputTokens ?? 0) + (usage.CacheCreationInputTokens ?? 0) + spent.Input),
                    OutputTokens = Tokens(usage.OutputTokens + spent.Output), CachedInputTokens = usage.CacheReadInputTokens is { } cached ? Tokens(cached) : null,
                    CacheWriteInputTokens = usage.CacheCreationInputTokens is { } written ? Tokens(written) : null, ReasoningTokens = Thought(counts)
                }
            };
        }

        /// <summary>
        /// The model's message with the thinking that came with it, kept for the provider to be given back. An answer
        /// that reached its limit keeps it too; one that broke off (Incomplete) comes here without it, since a part it
        /// stood beside may be missing.
        /// </summary>
        public static IntelligenceMessage Assistant(List<IntelligencePart> parts, JsonArray thinking)
        {
            var continuation = thinking.Count == 0 ? null : thinking.ToJsonString();
            return new IntelligenceMessage
            {
                Role = IntelligenceRole.Assistant, Parts = parts, Continuation = continuation,
                ContinuationProvider = continuation is null ? null : IntelligenceProviderAnthropic.PROVIDER_KEY
            };
        }

        /// <summary>
        /// A thinking block as it is kept: where it stood, after how many of the message's parts, and the block.
        /// </summary>
        public static JsonObject Kept(int at, JsonNode? block)
        {
            return new JsonObject { [AT] = at, [BLOCK] = block };
        }

        /// <summary>
        /// What summing up a conversation took: the service counts it apart from the answer's tokens.
        /// </summary>
        /// <param name="usage">The answer's usage.</param>
        /// <returns>The tokens read and written; zero where nothing was summed up.</returns>
        public static (long Input, long Output) Compacted(JsonElement usage)
        {
            if (usage.ValueKind != JsonValueKind.Object || !usage.TryGetProperty("iterations", out var iterations) || iterations.ValueKind != JsonValueKind.Array)
                return (0, 0);

            var spent = iterations.EnumerateArray().Where(iteration => String(iteration, "type") == COMPACTION).ToList();
            return (spent.Sum(iteration => Count(iteration, "input_tokens") + Count(iteration, "cache_read_input_tokens") + Count(iteration, "cache_creation_input_tokens")),
                spent.Sum(iteration => Count(iteration, "output_tokens")));

            static long Count(JsonElement holder, string name)
            {
                return holder.TryGetProperty(name, out var count) && count.ValueKind == JsonValueKind.Number && count.TryGetInt64(out var tokens) && tokens > 0 ? tokens : 0;
            }
        }

        /// <summary>
        /// The tokens of an answer that went into thinking.
        /// </summary>
        /// <param name="usage">The answer's usage.</param>
        /// <returns>The tokens, which the answer's own count includes; null where the service did not say.</returns>
        public static int? Thought(JsonElement usage)
        {
            return usage.ValueKind == JsonValueKind.Object && usage.TryGetProperty("output_tokens_details", out var details) && details.ValueKind == JsonValueKind.Object
                   && details.TryGetProperty("thinking_tokens", out var count) && count.ValueKind == JsonValueKind.Number && count.TryGetInt32(out var tokens) && tokens >= 0
                ? tokens
                : null;
        }

        /// <summary>
        /// Why the model stopped, from the service's stop reason.
        /// </summary>
        public static IntelligenceConversationStopKind StopOf(string? stop)
        {
            return stop switch
            {
                "end_turn" or "stop_sequence" or COMPACTION => IntelligenceConversationStopKind.Complete,
                "tool_use" => IntelligenceConversationStopKind.ToolCalls,
                "max_tokens" => IntelligenceConversationStopKind.OutputLimit,
                "refusal" => IntelligenceConversationStopKind.Refused,
                "model_context_window_exceeded" => IntelligenceConversationStopKind.ContextFull,
                _ => IntelligenceConversationStopKind.Incomplete
            };
        }

        /// <summary>
        /// A string member, or null.
        /// </summary>
        public static string? String(JsonElement element, string name)
        {
            return element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        }

        /// <summary>
        /// A count of tokens; null when it is none the service could have given.
        /// </summary>
        public static int? Tokens(long count)
        {
            return count is >= 0 and <= int.MaxValue ? (int)count : null;
        }

        // The summary the conversation goes on from, as the service signed it: where it stands first, and the model takes it.
        private static JsonObject? Summary(IntelligenceConversationRequest request, string model)
        {
            if (request.Messages.Count == 0 || request.Messages[0] is not { SummaryTo: not null, ContinuationProvider: IntelligenceProviderAnthropic.PROVIDER_KEY } first ||
                !ThinkingPolicyAnthropic.TakesCompaction(model))
                return null;

            return Thinking(first.Continuation).Select(kept => kept.Block).OfType<JsonObject>()
                .FirstOrDefault(block => block["type"]?.GetValue<string>() == COMPACTION)?.DeepClone().AsObject();
        }

        // The messages as the API's turns: a person's message right after the tools' answers is one user turn with them,
        // the answers first, as the API wants a turn that answers tool uses.
        private static List<JsonObject> Turns(IReadOnlyList<IntelligenceMessage> messages, bool takesHostMessages)
        {
            var turns = new List<JsonObject>();
            for (var index = 0; index < messages.Count; index++)
            {
                if (takesHostMessages && HostWords(messages, index) is { } words)
                {
                    var beside = messages[index].Clone();
                    beside.Parts = beside.Parts.Where(part => part is not IntelligenceTextPart { IsContext: false }).ToList();
                    Add(turns, Message(beside));
                    turns.Add(new JsonObject { ["role"] = "system", [CONTENT] = words });
                    continue;
                }

                Add(turns, Message(messages[index]));
            }

            return turns;
        }

        // The application's own words, where the service has a place for them: right after a person's turn, before the
        // model's or at the end. After the tools' answers they go with these: some models take the application's message
        // there for a stranger's.
        private static JsonArray? HostWords(IReadOnlyList<IntelligenceMessage> messages, int index)
        {
            var message = messages[index];
            if (!message.IsFromHost || message.Role != IntelligenceRole.User || !message.Parts.Any(part => part is IntelligenceTextPart { IsContext: true }))
                return null;

            if (index > 0 && messages[index - 1].Role == IntelligenceRole.Tool || index + 1 < messages.Count && messages[index + 1].Role != IntelligenceRole.Assistant)
                return null;

            var words = new JsonArray();
            foreach (var text in message.Parts.OfType<IntelligenceTextPart>().Where(part => !part.IsContext))
                Add(words, Text(text.Text));

            return words.Count == 0 ? null : words;
        }

        private static void Add(List<JsonObject> turns, (string Role, JsonArray Content) turn)
        {
            var (role, content) = turn;
            if (role != "user" || turns.Count == 0 || turns[^1]["role"]?.GetValue<string>() != "user" || turns[^1][CONTENT] is not JsonArray before)
            {
                turns.Add(new JsonObject { ["role"] = role, [CONTENT] = content });
                return;
            }

            foreach (var block in content.ToList())
            {
                content.Remove(block);
                before.Add(block);
            }
        }

        private static (string Role, JsonArray Content) Message(IntelligenceMessage message)
        {
            var content = new JsonArray();
            switch (message.Role)
            {
                case IntelligenceRole.User:
                    foreach (var part in message.Parts)
                        Add(content, Block(part));
                    return ("user", content);

                case IntelligenceRole.Assistant:
                    // The thinking that came with the model's answer goes back where it stood, as it came, and only to Claude.
                    var thinking = message.ContinuationProvider == IntelligenceProviderAnthropic.PROVIDER_KEY ? Thinking(message.Continuation) : [];
                    for (var at = 0; at <= message.Parts.Count; at++)
                    {
                        foreach (var (_, block) in thinking.Where(kept => kept.At == at || at == message.Parts.Count && kept.At > at))
                            content.Add(block.DeepClone());

                        if (at == message.Parts.Count)
                            break;

                        Add(content, message.Parts[at] switch
                        {
                            IntelligenceTextPart text => Text(text.Text),
                            IntelligenceToolCallPart call => new JsonObject { ["type"] = "tool_use", ["id"] = call.CallId, ["name"] = call.Name, ["input"] = JsonNode.Parse(call.Arguments) },
                            _ => throw new ArgumentException("The model's message holds text and tool calls only.")
                        });
                    }

                    return ("assistant", content);

                default:
                    foreach (var result in message.Parts.OfType<IntelligenceToolResultPart>())
                    {
                        var answer = new JsonObject { ["type"] = "tool_result", ["tool_use_id"] = result.CallId, ["is_error"] = result.IsError };
                        var blocks = new JsonArray();
                        foreach (var part in result.Content)
                            Add(blocks, Block(part));

                        // An answer of nothing is a result without content: an empty text block is refused.
                        if (blocks.Count > 0)
                            answer["content"] = blocks;

                        content.Add(answer);
                    }

                    return ("user", content);
            }
        }

        // The kept thinking of a message, each block with its place; an older message kept its blocks without places,
        // first. What is not Claude's thinking is no continuation of this provider.
        private static List<(int At, JsonNode Block)> Thinking(string? continuation)
        {
            if (string.IsNullOrWhiteSpace(continuation))
                return [];

            try
            {
                if (JsonNode.Parse(continuation) is not JsonArray kept)
                    throw new ArgumentException("The message's continuation is not Claude's thinking.");

                var blocks = new List<(int At, JsonNode Block)>();
                foreach (var item in kept.OfType<JsonObject>())
                {
                    if (item[BLOCK] is JsonObject block && item[AT] is JsonValue at && at.TryGetValue<int>(out var place))
                        blocks.Add((Math.Max(place, 0), block));
                    else if (item["type"] is not null)
                        blocks.Add((0, item));
                }

                return blocks;
            }
            catch (JsonException exception)
            {
                throw new ArgumentException("The message's continuation is not Claude's thinking.", exception);
            }
        }

        private static JsonNode? Block(IntelligencePart part)
        {
            return part switch
            {
                IntelligenceTextPart text => Text(text.Text),
                IntelligenceImagePart image => new JsonObject
                {
                    ["type"] = "image",
                    ["source"] = new JsonObject { ["type"] = "base64", ["media_type"] = image.MediaType, ["data"] = Convert.ToBase64String(image.Data) }
                },
                _ => throw new ArgumentException("A person's message and a tool's answer hold text and images only.")
            };
        }

        // A text block; none for an empty text, which the API refuses.
        private static JsonObject? Text(string text)
        {
            return string.IsNullOrEmpty(text) ? null : new JsonObject { ["type"] = "text", ["text"] = text };
        }

        private static void Add(JsonArray content, JsonNode? block)
        {
            if (block is not null)
                content.Add(block);
        }

        private static JsonObject Choice(IntelligenceToolChoice choice)
        {
            return choice.Kind switch
            {
                IntelligenceToolChoiceKind.None => new JsonObject { ["type"] = "none" },
                IntelligenceToolChoiceKind.Required => new JsonObject { ["type"] = "any" },
                IntelligenceToolChoiceKind.Specific => new JsonObject { ["type"] = "tool", ["name"] = choice.Name },
                _ => new JsonObject { ["type"] = "auto" }
            };
        }

        private static void Mark(JsonObject? block)
        {
            if (block is not null)
                block[CACHE_CONTROL] = new JsonObject { ["type"] = "ephemeral" };
        }

        private static JsonElement Element(JsonNode node)
        {
            using var document = JsonDocument.Parse(node.ToJsonString());
            return document.RootElement.Clone();
        }

        #endregion
    }
}
