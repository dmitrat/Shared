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
    /// A conversation in Chat Completions' words, for the servers that copy OpenAI's protocol: the instructions as the system message, a person's text and images,
    /// the model's text and tool calls, each tool's answer as a tool message naming its call; the tools as functions;
    /// and the answer read back into the provider-neutral response.
    /// </summary>
    internal static class ConversationWireOpenAI
    {
        #region Constants

        /// <summary>What a tool's failed answer begins with: the protocol has no flag for it.</summary>
        public const string ERROR_MARK = "[error] ";

        #endregion

        #region Functions

        /// <summary>
        /// The request's body.
        /// </summary>
        /// <exception cref="IntelligenceCapabilityException">An image in a tool's answer, or a final schema with tools.</exception>
        public static string Body(IntelligenceConversationRequest request, string model, string? effort, bool stream)
        {
            if (!string.IsNullOrWhiteSpace(request.AnswerSchema) && request.Tools.Count > 0)
                throw new IntelligenceCapabilityException(request.Label, IntelligenceCapability.StructuredOutputWithTools);

            if (request.IsCompaction)
                throw new IntelligenceCapabilityException(request.Label, IntelligenceCapability.Compaction);

            var messages = new JsonArray();
            if (!string.IsNullOrWhiteSpace(request.Instructions))
                messages.Add(new JsonObject { ["role"] = "system", ["content"] = request.Instructions });

            foreach (var message in request.Messages)
                foreach (var node in Messages(message, request.Label))
                    messages.Add(node);

            var body = new JsonObject { ["model"] = model, ["messages"] = messages, ["stream"] = stream, ["max_tokens"] = request.MaximumOutputTokens };
            if (effort is not null)
                body["reasoning_effort"] = effort;
            if (request.Temperature is { } temperature)
                body["temperature"] = temperature;
            if (request.Seed is { } seed)
                body["seed"] = seed;

            if (request.Tools.Count > 0)
            {
                body["tools"] = new JsonArray(request.Tools.Select(tool => (JsonNode)new JsonObject
                {
                    ["type"] = "function",
                    ["function"] = new JsonObject { ["name"] = tool.Name, ["description"] = tool.Description, ["parameters"] = JsonNode.Parse(tool.InputSchema) }
                }).ToArray());
                body["tool_choice"] = Choice(request.ToolChoice ?? IntelligenceToolChoice.AUTO);
            }

            if (!string.IsNullOrWhiteSpace(request.AnswerSchema))
            {
                if (Parse(request.AnswerSchema) is not JsonObject schema)
                    throw new ArgumentException("The answer's schema is not a JSON object.", nameof(request));

                body["response_format"] = new JsonObject { ["type"] = "json_schema", ["json_schema"] = new JsonObject { ["name"] = "answer", ["schema"] = schema } };
            }

            return body.ToJsonString();
        }

        /// <summary>
        /// The response read from a whole answer.
        /// </summary>
        /// <exception cref="IntelligenceEnvelopeException">The answer could not be read.</exception>
        public static IntelligenceConversationResponse Response(string text, string? label)
        {
            try
            {
                using var document = JsonDocument.Parse(text);
                var root = document.RootElement;
                var choice = root.GetProperty("choices")[0];
                var message = choice.GetProperty("message");
                var parts = new List<IntelligencePart>();
                if (String(message, "content") is { Length: > 0 } content)
                    parts.Add(new IntelligenceTextPart(content));

                var isBroken = false;
                if (message.TryGetProperty("tool_calls", out var calls) && calls.ValueKind == JsonValueKind.Array)
                {
                    foreach (var call in calls.EnumerateArray())
                    {
                        var function = call.GetProperty("function");
                        var arguments = String(function, "arguments") ?? "{}";
                        if (IntelligenceConversationCheck.IsWholeArguments(arguments))
                            parts.Add(new IntelligenceToolCallPart(String(call, "id") is { Length: > 0 } id ? id : NewCallId(), String(function, "name") ?? string.Empty, arguments));
                        else
                            isBroken = true;
                    }
                }

                var refused = String(message, "refusal") is { Length: > 0 };
                var stop = refused ? IntelligenceConversationStopKind.Refused : StopOf(String(choice, "finish_reason"));
                return new IntelligenceConversationResponse
                {
                    Message = new IntelligenceMessage { Role = IntelligenceRole.Assistant, Parts = parts },
                    Stop = isBroken ? IntelligenceConversationStopKind.Incomplete : stop,
                    ModelId = String(root, "model") ?? string.Empty,
                    Usage = UsageOf(root)
                };
            }
            catch (Exception exception) when (exception is JsonException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException)
            {
                throw new IntelligenceEnvelopeException(label);
            }
        }

        // JSON text as a node; null for what is not JSON.
        private static JsonNode? Parse(string text)
        {
            try
            {
                return JsonNode.Parse(text);
            }
            catch (JsonException)
            {
                return null;
            }
        }

        /// <summary>
        /// Why the model stopped, from the service's finish reason.
        /// </summary>
        public static IntelligenceConversationStopKind StopOf(string? finish)
        {
            return finish switch
            {
                "stop" => IntelligenceConversationStopKind.Complete,
                "tool_calls" or "function_call" => IntelligenceConversationStopKind.ToolCalls,
                "length" => IntelligenceConversationStopKind.OutputLimit,
                "content_filter" => IntelligenceConversationStopKind.Refused,
                _ => IntelligenceConversationStopKind.Incomplete
            };
        }

        /// <summary>
        /// The tokens of an answer or a stream's chunk; what is not counted is null.
        /// </summary>
        public static IntelligenceUsage UsageOf(JsonElement root)
        {
            if (!root.TryGetProperty("usage", out var usage) || usage.ValueKind != JsonValueKind.Object)
                return new IntelligenceUsage();

            return new IntelligenceUsage
            {
                InputTokens = Count(usage, "prompt_tokens"),
                OutputTokens = Count(usage, "completion_tokens"),
                CachedInputTokens = Count(usage, "prompt_tokens_details", "cached_tokens"),
                CacheWriteInputTokens = Count(usage, "prompt_tokens_details", "cache_write_tokens"),
                ReasoningTokens = Count(usage, "completion_tokens_details", "reasoning_tokens")
            };
        }

        /// <summary>
        /// An id for a call a server sent without one: unique, so no later call of the conversation shares it.
        /// </summary>
        public static string NewCallId()
        {
            return "call_" + Guid.NewGuid().ToString("N");
        }

        /// <summary>
        /// A string member, or null.
        /// </summary>
        public static string? String(JsonElement element, string name)
        {
            return element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        }

        /// <summary>
        /// A count of tokens, or null.
        /// </summary>
        public static int? Count(JsonElement element, string name)
        {
            return element.TryGetProperty(name, out var count) && count.ValueKind == JsonValueKind.Number && count.TryGetInt32(out var tokens) && tokens >= 0 ? tokens : null;
        }

        /// <summary>
        /// A count of tokens among the details of another, or null.
        /// </summary>
        public static int? Count(JsonElement element, string details, string name)
        {
            return element.TryGetProperty(details, out var holder) && holder.ValueKind == JsonValueKind.Object ? Count(holder, name) : null;
        }

        private static IEnumerable<JsonNode> Messages(IntelligenceMessage message, string? label)
        {
            switch (message.Role)
            {
                case IntelligenceRole.User:
                    yield return new JsonObject { ["role"] = "user", ["content"] = Content(message.Parts) };
                    break;

                case IntelligenceRole.Assistant:
                    var assistant = new JsonObject { ["role"] = "assistant", ["content"] = message.Text.Length == 0 ? null : message.Text };
                    if (message.ToolCalls.Count > 0)
                    {
                        assistant["tool_calls"] = new JsonArray(message.ToolCalls.Select(call => (JsonNode)new JsonObject
                        {
                            ["id"] = call.CallId, ["type"] = "function", ["function"] = new JsonObject { ["name"] = call.Name, ["arguments"] = call.Arguments }
                        }).ToArray());
                    }

                    yield return assistant;
                    break;

                case IntelligenceRole.Tool:
                    foreach (var result in message.Parts.OfType<IntelligenceToolResultPart>())
                    {
                        if (result.Content.Any(part => part is IntelligenceImagePart))
                            throw new IntelligenceCapabilityException(label, IntelligenceCapability.ImageToolResults);

                        var text = string.Concat(result.Content.OfType<IntelligenceTextPart>().Select(part => part.Text));
                        yield return new JsonObject { ["role"] = "tool", ["tool_call_id"] = result.CallId, ["content"] = result.IsError ? ERROR_MARK + text : text };
                    }

                    break;
            }
        }

        // A person's text alone goes as a string; with an image, as parts.
        private static JsonNode Content(IReadOnlyList<IntelligencePart> parts)
        {
            if (parts.Count == 1 && parts[0] is IntelligenceTextPart only)
                return JsonValue.Create(only.Text);

            return new JsonArray(parts.Select(part => part switch
            {
                IntelligenceImagePart image => (JsonNode)new JsonObject
                {
                    ["type"] = "image_url",
                    ["image_url"] = new JsonObject { ["url"] = $"data:{image.MediaType};base64,{Convert.ToBase64String(image.Data)}" }
                },
                IntelligenceTextPart text => new JsonObject { ["type"] = "text", ["text"] = text.Text },
                _ => throw new ArgumentException("A person's message holds text and images only.")
            }).ToArray());
        }

        private static JsonNode Choice(IntelligenceToolChoice choice)
        {
            return choice.Kind switch
            {
                IntelligenceToolChoiceKind.None => JsonValue.Create("none"),
                IntelligenceToolChoiceKind.Required => JsonValue.Create("required"),
                IntelligenceToolChoiceKind.Specific => new JsonObject { ["type"] = "function", ["function"] = new JsonObject { ["name"] = choice.Name } },
                _ => JsonValue.Create("auto")
            };
        }

        #endregion
    }
}
