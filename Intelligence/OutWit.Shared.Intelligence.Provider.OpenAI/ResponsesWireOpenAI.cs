using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using OutWit.Shared.Intelligence.Providers.Exceptions;
using OutWit.Shared.Intelligence.Providers.Model;
using OutWit.Shared.Intelligence.Providers.Utils;

namespace OutWit.Shared.Intelligence.Provider.OpenAI
{
    /// <summary>
    /// A conversation in the Responses API's words, OpenAI's own: the instructions as the first message, a person's text
    /// and images, the model's reasoning (given back where it stood, as it came), its texts and calls, each tool's answer
    /// naming its call; and the answer read back into the provider-neutral response. The service keeps nothing.
    /// </summary>
    internal static class ResponsesWireOpenAI
    {
        #region Constants

        /// <summary>What a message's continuation belongs to.</summary>
        public const string PROVIDER = IntelligenceProviderOpenAI.PROVIDER_KEY;

        // What is kept beside a message's parts: where it stood among them, and a reasoning item whole or a text's phase.
        private const string AT = "at";

        private const string ITEM = "item";

        private const string PHASE = "phase";

        private const string ENCRYPTED = "encrypted_content";

        // The service refuses a smaller limit.
        private const int MINIMUM_OUTPUT_TOKENS = 16;

        #endregion

        #region Functions

        /// <summary>
        /// The request's body.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <param name="model">The model it goes to.</param>
        /// <param name="effort">The effort it is asked with; null to name none.</param>
        /// <param name="isCached">Whether the service may keep what the next request begins with; it does so unless told not to.</param>
        /// <param name="isStreamed">Whether the answer comes as a stream.</param>
        /// <param name="hasReasoning">Whether the model's earlier reasoning goes back to it.</param>
        /// <exception cref="IntelligenceCapabilityException">A summary, which this provider does not ask the service for.</exception>
        public static string Body(IntelligenceConversationRequest request, string model, string? effort, bool isCached, bool isStreamed, bool hasReasoning)
        {
            if (request.IsCompaction)
                throw new IntelligenceCapabilityException(request.Label, IntelligenceCapability.Compaction);

            // The instructions are a message and not the field of their name: some models keep only messages in the cache.
            var input = new JsonArray();
            if (!string.IsNullOrWhiteSpace(request.Instructions))
                input.Add(new JsonObject { ["role"] = "developer", ["content"] = request.Instructions });

            foreach (var item in request.Messages.SelectMany(message => Items(message, hasReasoning)))
                input.Add(item);

            var body = new JsonObject
            {
                ["model"] = model, ["input"] = input, ["store"] = false, ["stream"] = isStreamed,
                ["max_output_tokens"] = Math.Max(request.MaximumOutputTokens, MINIMUM_OUTPUT_TOKENS)
            };
            if (effort is not null)
                body["reasoning"] = new JsonObject { ["effort"] = effort };
            if (request.Temperature is { } temperature)
                body["temperature"] = temperature;
            if (!isCached)
                body["prompt_cache_options"] = new JsonObject { ["mode"] = "explicit" };

            // The service takes no seed. Without strict said to be false it holds a schema to rules of its own.
            if (request.Tools.Count > 0)
            {
                body["tools"] = new JsonArray(request.Tools.Select(tool => (JsonNode)new JsonObject
                {
                    ["type"] = "function", ["name"] = tool.Name, ["description"] = tool.Description, ["parameters"] = JsonNode.Parse(tool.InputSchema), ["strict"] = false
                }).ToArray());
                body["tool_choice"] = Choice(request.ToolChoice ?? IntelligenceToolChoice.AUTO);
            }

            if (!string.IsNullOrWhiteSpace(request.AnswerSchema))
            {
                body["text"] = new JsonObject
                {
                    ["format"] = new JsonObject { ["type"] = "json_schema", ["name"] = "answer", ["schema"] = JsonNode.Parse(request.AnswerSchema), ["strict"] = false }
                };
            }

            return body.ToJsonString();
        }

        /// <summary>
        /// Whether a request gives the model reasoning of its own back.
        /// </summary>
        public static bool HasReasoning(IntelligenceConversationRequest request)
        {
            return request.Messages.Any(message => Kept(message).Any(kept => kept.Item is not null));
        }

        /// <summary>
        /// The response read from a whole answer.
        /// </summary>
        /// <exception cref="IntelligenceEnvelopeException">The answer could not be read.</exception>
        /// <exception cref="IntelligenceTransportException">The answer says that the service failed.</exception>
        public static IntelligenceConversationResponse Response(string text, string? label)
        {
            try
            {
                using var document = JsonDocument.Parse(text);
                var root = document.RootElement;
                if (root.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object)
                    throw FailureOpenAI.Of(label, error);

                var parts = new List<IntelligencePart>();
                var kept = new JsonArray();
                var isRefused = false;
                var isBroken = false;
                foreach (var item in root.GetProperty("output").EnumerateArray())
                {
                    switch (ConversationWireOpenAI.String(item, "type"))
                    {
                        case "message":
                            isRefused |= IsRefusal(item);
                            if (TextOf(item) is { Length: > 0 } words)
                            {
                                Keep(kept, parts.Count, item);
                                parts.Add(new IntelligenceTextPart(words));
                            }

                            break;

                        case "function_call":
                            var arguments = ConversationWireOpenAI.String(item, "arguments") is { Length: > 0 } given ? given : "{}";
                            if (IsCutOff(item) || !IntelligenceConversationCheck.IsWholeArguments(arguments))
                                isBroken = true;
                            else
                                parts.Add(new IntelligenceToolCallPart(ConversationWireOpenAI.String(item, "call_id") is { Length: > 0 } id ? id : ConversationWireOpenAI.NewCallId(),
                                    ConversationWireOpenAI.String(item, "name") ?? string.Empty, arguments));
                            break;

                        case "reasoning":
                            Keep(kept, parts.Count, item);
                            break;
                    }
                }

                var response = new IntelligenceConversationResponse
                {
                    Message = new IntelligenceMessage { Role = IntelligenceRole.Assistant, Parts = parts },
                    Stop = isBroken ? IntelligenceConversationStopKind.Incomplete : StopOf(root, isRefused, parts.Any(part => part is IntelligenceToolCallPart)),
                    ModelId = ConversationWireOpenAI.String(root, "model") ?? string.Empty,
                    Usage = UsageOf(root)
                };
                Carry(response, kept);
                return response;
            }
            catch (Exception exception) when (exception is JsonException or KeyNotFoundException or InvalidOperationException)
            {
                throw new IntelligenceEnvelopeException(label);
            }
        }

        /// <summary>
        /// Keeps what an item of the answer needs back beside its text: a reasoning item whole, the phase of a text. Reasoning
        /// without its encrypted content is nothing the service could take back.
        /// </summary>
        /// <param name="kept">What is kept of the message.</param>
        /// <param name="at">After how many of the message's parts the item stood.</param>
        /// <param name="item">The item, whole.</param>
        public static void Keep(JsonArray kept, int at, JsonElement item)
        {
            if (ConversationWireOpenAI.String(item, "type") != "reasoning")
            {
                if (ConversationWireOpenAI.String(item, PHASE) is { Length: > 0 } phase)
                    kept.Add(new JsonObject { [AT] = at, [PHASE] = phase });
            }
            else if (ConversationWireOpenAI.String(item, ENCRYPTED) is { Length: > 0 })
            {
                kept.Add(new JsonObject { [AT] = at, [ITEM] = JsonNode.Parse(item.GetRawText()) });
            }
        }

        /// <summary>
        /// Gives a response's message what was kept of it. An answer that broke off keeps nothing, since a part it stood
        /// beside may be missing; reasoning nothing came after is of no use to the next request.
        /// </summary>
        /// <param name="response">The response.</param>
        /// <param name="kept">What was kept.</param>
        public static void Carry(IntelligenceConversationResponse response, JsonArray kept)
        {
            var useful = kept.OfType<JsonObject>().Where(entry => entry[AT]!.GetValue<int>() < response.Message.Parts.Count).Select(entry => entry.DeepClone()).ToArray();
            if (response.Stop == IntelligenceConversationStopKind.Incomplete || useful.Length == 0)
                return;

            response.Message.Continuation = new JsonArray(useful).ToJsonString();
            response.Message.ContinuationProvider = PROVIDER;
        }

        /// <summary>
        /// Why the model stopped, from the ended response.
        /// </summary>
        /// <param name="response">The response's object.</param>
        /// <param name="isRefused">Whether the model refused.</param>
        /// <param name="hasCalls">Whether it called tools.</param>
        public static IntelligenceConversationStopKind StopOf(JsonElement response, bool isRefused, bool hasCalls)
        {
            if (isRefused)
                return IntelligenceConversationStopKind.Refused;

            if (ConversationWireOpenAI.String(response, "status") == "completed")
                return hasCalls ? IntelligenceConversationStopKind.ToolCalls : IntelligenceConversationStopKind.Complete;

            var reason = response.TryGetProperty("incomplete_details", out var details) ? ConversationWireOpenAI.String(details, "reason") : null;
            return reason switch
            {
                "max_output_tokens" => IntelligenceConversationStopKind.OutputLimit,
                "content_filter" => IntelligenceConversationStopKind.Refused,
                _ => IntelligenceConversationStopKind.Incomplete
            };
        }

        /// <summary>
        /// The tokens of an ended response; what is not counted is null.
        /// </summary>
        public static IntelligenceUsage UsageOf(JsonElement response)
        {
            if (!response.TryGetProperty("usage", out var usage) || usage.ValueKind != JsonValueKind.Object)
                return new IntelligenceUsage();

            return new IntelligenceUsage
            {
                InputTokens = ConversationWireOpenAI.Count(usage, "input_tokens"), OutputTokens = ConversationWireOpenAI.Count(usage, "output_tokens"),
                CachedInputTokens = ConversationWireOpenAI.Count(usage, "input_tokens_details", "cached_tokens"),
                CacheWriteInputTokens = ConversationWireOpenAI.Count(usage, "input_tokens_details", "cache_write_tokens"),
                ReasoningTokens = ConversationWireOpenAI.Count(usage, "output_tokens_details", "reasoning_tokens")
            };
        }

        /// <summary>
        /// The text of a message item: its texts joined, a refusal's words left out.
        /// </summary>
        public static string TextOf(JsonElement item)
        {
            return string.Concat(Content(item).Where(part => ConversationWireOpenAI.String(part, "type") == "output_text").Select(part => ConversationWireOpenAI.String(part, "text")));
        }

        /// <summary>
        /// Whether a message item holds the model's refusal.
        /// </summary>
        public static bool IsRefusal(JsonElement item)
        {
            return Content(item).Any(part => ConversationWireOpenAI.String(part, "type") == "refusal");
        }

        /// <summary>
        /// Whether the service cut an item off before its end.
        /// </summary>
        public static bool IsCutOff(JsonElement item)
        {
            return ConversationWireOpenAI.String(item, "status") is "incomplete" or "in_progress";
        }

        private static IEnumerable<JsonElement> Content(JsonElement item)
        {
            return item.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array ? content.EnumerateArray() : [];
        }

        private static IEnumerable<JsonNode> Items(IntelligenceMessage message, bool hasReasoning)
        {
            switch (message.Role)
            {
                case IntelligenceRole.User:
                    yield return new JsonObject { ["role"] = "user", ["content"] = Said(message.Parts) };
                    break;

                case IntelligenceRole.Assistant:
                    // The reasoning stands before the text or the call it led to: after it, the service passes it over in silence.
                    var kept = Kept(message);
                    for (var at = 0; at < message.Parts.Count; at++)
                    {
                        foreach (var reasoning in kept.Where(entry => hasReasoning && entry.At == at && entry.Item is not null))
                            yield return reasoning.Item!.DeepClone();

                        if (message.Parts[at] is IntelligenceToolCallPart call)
                            yield return new JsonObject { ["type"] = "function_call", ["call_id"] = call.CallId, ["name"] = call.Name, ["arguments"] = call.Arguments };
                        else if (message.Parts[at] is IntelligenceTextPart { Text.Length: > 0 } text)
                            yield return Text(text.Text, kept.FirstOrDefault(entry => entry.At == at && entry.Phase is not null).Phase);
                    }

                    break;

                case IntelligenceRole.Tool:
                    foreach (var result in message.Parts.OfType<IntelligenceToolResultPart>())
                        yield return new JsonObject { ["type"] = "function_call_output", ["call_id"] = result.CallId, ["output"] = Output(result) };

                    break;
            }
        }

        private static JsonObject Text(string text, string? phase)
        {
            var message = new JsonObject
            {
                ["type"] = "message", ["role"] = "assistant", ["content"] = new JsonArray(new JsonObject { ["type"] = "output_text", ["text"] = text })
            };
            if (phase is not null)
                message[PHASE] = phase;

            return message;
        }

        // A tool's text goes as a string; with an image, as parts. The protocol has no flag for an answer that failed.
        private static JsonNode Output(IntelligenceToolResultPart result)
        {
            if (!result.Content.Any(part => part is IntelligenceImagePart))
            {
                var text = string.Concat(result.Content.OfType<IntelligenceTextPart>().Select(part => part.Text));
                return JsonValue.Create(result.IsError ? ConversationWireOpenAI.ERROR_MARK + text : text);
            }

            return Said(result.IsError ? [new IntelligenceTextPart(ConversationWireOpenAI.ERROR_MARK), .. result.Content] : result.Content);
        }

        private static JsonArray Said(IReadOnlyList<IntelligencePart> parts)
        {
            return new JsonArray(parts.Select(part => part switch
            {
                IntelligenceImagePart image => (JsonNode)new JsonObject
                {
                    ["type"] = "input_image", ["image_url"] = $"data:{image.MediaType};base64,{Convert.ToBase64String(image.Data)}", ["detail"] = "auto"
                },
                IntelligenceTextPart text => new JsonObject { ["type"] = "input_text", ["text"] = text.Text },
                _ => throw new ArgumentException("A person's message and a tool's answer hold text and images only.")
            }).ToArray());
        }

        private static JsonNode Choice(IntelligenceToolChoice choice)
        {
            return choice.Kind switch
            {
                IntelligenceToolChoiceKind.None => JsonValue.Create("none"),
                IntelligenceToolChoiceKind.Required => JsonValue.Create("required"),
                IntelligenceToolChoiceKind.Specific => new JsonObject { ["type"] = "function", ["name"] = choice.Name },
                _ => JsonValue.Create("auto")
            };
        }

        // What was kept of a message of the model; nothing for a message of another provider's.
        private static List<(int At, JsonObject? Item, string? Phase)> Kept(IntelligenceMessage message)
        {
            if (message.Role != IntelligenceRole.Assistant || message.ContinuationProvider != PROVIDER || string.IsNullOrWhiteSpace(message.Continuation))
                return [];

            try
            {
                if (JsonNode.Parse(message.Continuation) is not JsonArray kept)
                    throw new ArgumentException("The message's continuation is not OpenAI's reasoning.");

                var entries = new List<(int At, JsonObject? Item, string? Phase)>();
                foreach (var entry in kept.OfType<JsonObject>())
                {
                    if (entry[AT] is JsonValue at && at.TryGetValue<int>(out var place))
                        entries.Add((place, entry[ITEM] as JsonObject, entry[PHASE] is JsonValue phase && phase.TryGetValue<string>(out var word) ? word : null));
                }

                return entries;
            }
            catch (JsonException exception)
            {
                throw new ArgumentException("The message's continuation is not OpenAI's reasoning.", exception);
            }
        }

        #endregion
    }
}
