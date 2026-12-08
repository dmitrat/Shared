using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Anthropic.Models.Messages;
using OutWit.Shared.Intelligence.Providers;

namespace OutWit.Shared.Intelligence.Provider.Anthropic
{
    /// <summary>
    /// A conversation in the Messages API's words, built as the API's own JSON and handed to the SDK: a person's text
    /// and images, the model's thinking (given back as it came), text and tool uses, each tool's answer as a tool result
    /// naming its use; the tools and the choice of them; and the answer read back into the provider-neutral response.
    /// </summary>
    internal static class AnthropicConversationWire
    {
        #region Functions

        /// <summary>
        /// The request's parameters.
        /// </summary>
        /// <exception cref="IntelligenceCapabilityException">A final schema with tools.</exception>
        public static MessageCreateParams Parameters(IntelligenceConversationRequest request, string model)
        {
            if (!string.IsNullOrWhiteSpace(request.AnswerSchema) && request.Tools.Count > 0)
                throw new IntelligenceCapabilityException(request.Label, IntelligenceCapability.StructuredOutputWithTools);

            var parameters = new MessageCreateParams
            {
                Model = model, MaxTokens = request.MaximumOutputTokens, System = request.Instructions,
                Messages = request.Messages.Select(Message).ToList()
            };

            if (request.Tools.Count > 0)
            {
                parameters = parameters with
                {
                    Tools = request.Tools.Select(tool => new ToolUnion(Element(new JsonObject
                    {
                        ["name"] = tool.Name, ["description"] = tool.Description, ["input_schema"] = JsonNode.Parse(tool.InputSchema)
                    }))).ToList(),
                    ToolChoice = new ToolChoice(Element(Choice(request.ToolChoice ?? IntelligenceToolChoice.AUTO)))
                };
            }

            if (!string.IsNullOrWhiteSpace(request.AnswerSchema))
                parameters = parameters with { OutputConfig = new OutputConfig { Format = new JsonOutputFormat { Schema = IntelligenceProviderAnthropic.Schema(request.AnswerSchema) } } };

            // Claude's API takes no sampling parameters: the request's temperature and seed are not sent.
            return ThinkingPolicyAnthropic.Apply(parameters, model, request.Reasoning);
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
                        thinking.Add(JsonNode.Parse(json.GetRawText()));
                        break;
                }
            }

            var stop = StopOf(message.StopReason?.Raw());
            return new IntelligenceConversationResponse
            {
                Message = Assistant(parts, thinking),
                Stop = isBroken ? IntelligenceConversationStopKind.Incomplete : stop,
                ModelId = message.Model.Raw() ?? string.Empty,
                Usage = new IntelligenceUsage
                {
                    InputTokens = Tokens(message.Usage.InputTokens), OutputTokens = Tokens(message.Usage.OutputTokens),
                    CachedInputTokens = message.Usage.CacheReadInputTokens is { } cached ? Tokens(cached) : null
                }
            };
        }

        /// <summary>
        /// The model's message with the thinking that came with it, kept for the provider to be given back.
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
        /// Why the model stopped, from the service's stop reason.
        /// </summary>
        public static IntelligenceConversationStopKind StopOf(string? stop)
        {
            return stop switch
            {
                "end_turn" or "stop_sequence" => IntelligenceConversationStopKind.Complete,
                "tool_use" => IntelligenceConversationStopKind.ToolCalls,
                "max_tokens" => IntelligenceConversationStopKind.OutputLimit,
                "refusal" => IntelligenceConversationStopKind.Refused,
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

        private static MessageParam Message(IntelligenceMessage message)
        {
            var content = new JsonArray();
            switch (message.Role)
            {
                case IntelligenceRole.User:
                    foreach (var part in message.Parts)
                        content.Add(Block(part));
                    return new MessageParam(Element(new JsonObject { ["role"] = "user", ["content"] = content }));

                case IntelligenceRole.Assistant:
                    // The thinking that came with the model's tool uses goes back first, as it came, and only to Claude.
                    if (message.ContinuationProvider == IntelligenceProviderAnthropic.PROVIDER_KEY && message.Continuation is { } kept && JsonNode.Parse(kept) is JsonArray thinking)
                    {
                        foreach (var block in thinking)
                            content.Add(block?.DeepClone());
                    }

                    foreach (var part in message.Parts)
                    {
                        content.Add(part switch
                        {
                            IntelligenceTextPart text => new JsonObject { ["type"] = "text", ["text"] = text.Text },
                            IntelligenceToolCallPart call => new JsonObject { ["type"] = "tool_use", ["id"] = call.CallId, ["name"] = call.Name, ["input"] = JsonNode.Parse(call.Arguments) },
                            _ => throw new ArgumentException("The model's message holds text and tool calls only.")
                        });
                    }

                    return new MessageParam(Element(new JsonObject { ["role"] = "assistant", ["content"] = content }));

                default:
                    foreach (var result in message.Parts.OfType<IntelligenceToolResultPart>())
                    {
                        content.Add(new JsonObject
                        {
                            ["type"] = "tool_result", ["tool_use_id"] = result.CallId, ["is_error"] = result.IsError,
                            ["content"] = new JsonArray(result.Content.Select(Block).ToArray())
                        });
                    }

                    return new MessageParam(Element(new JsonObject { ["role"] = "user", ["content"] = content }));
            }
        }

        private static JsonNode Block(IntelligencePart part)
        {
            return part switch
            {
                IntelligenceTextPart text => new JsonObject { ["type"] = "text", ["text"] = text.Text },
                IntelligenceImagePart image => new JsonObject
                {
                    ["type"] = "image",
                    ["source"] = new JsonObject { ["type"] = "base64", ["media_type"] = image.MediaType, ["data"] = Convert.ToBase64String(image.Data) }
                },
                _ => throw new ArgumentException("A person's message and a tool's answer hold text and images only.")
            };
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

        private static JsonElement Element(JsonNode node)
        {
            using var document = JsonDocument.Parse(node.ToJsonString());
            return document.RootElement.Clone();
        }

        #endregion
    }
}
