using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using OutWit.Shared.Intelligence.Providers.Exceptions;
using OutWit.Shared.Intelligence.Providers.Model;
using OutWit.Shared.Intelligence.Providers.Utils;

namespace OutWit.Shared.Intelligence.Provider.Ollama
{
    /// <summary>
    /// A conversation in the words of Ollama's own API: the instructions as the system message, a person's text with their
    /// images, the model's text and tool calls, each tool's answer as a tool message naming its tool; and the answer read
    /// back into the provider-neutral response.
    /// </summary>
    internal static class ConversationWireOllama
    {
        #region Constants

        /// <summary>What a tool's failed answer begins with: the API has no flag for it.</summary>
        public const string ERROR_MARK = "[error] ";

        private const string LENGTH = "length";

        #endregion

        #region Functions

        /// <summary>
        /// The request's body. A conversation longer than the context is refused by the server, and an answer that fills it
        /// ends: by default the server cuts away the conversation's beginning in silence, the instructions first.
        /// </summary>
        /// <param name="request">The request, checked.</param>
        /// <param name="model">The model's name.</param>
        /// <param name="known">What is known of the model.</param>
        /// <param name="connection">The connection.</param>
        /// <param name="stream">Whether the answer is streamed.</param>
        /// <returns>The body, as JSON.</returns>
        public static string Body(IntelligenceConversationRequest request, string model, ModelOllama known, IntelligenceConnection connection, bool stream)
        {
            var options = new JsonObject { ["num_predict"] = request.MaximumOutputTokens };
            if (connection.ContextTokens is { } context)
                options["num_ctx"] = context;
            if (request.Temperature is { } temperature)
                options["temperature"] = temperature;
            if (request.Seed is { } seed)
                options["seed"] = seed;

            var body = new JsonObject
            {
                ["model"] = model, ["messages"] = Messages(request), ["stream"] = stream, ["truncate"] = false, ["shift"] = false, ["options"] = options
            };
            if (known.Think(request.Reasoning) is { } think)
                body["think"] = think is string effort ? effort : JsonValue.Create((bool)think);
            if (connection.KeepLoaded is { } keep)
                body["keep_alive"] = keep == Timeout.InfiniteTimeSpan ? -1 : (long)Math.Ceiling(keep.TotalSeconds);

            // The API has no choice of a tool: a turn that may call none is offered none.
            if (request.Tools.Count > 0 && request.ToolChoice?.Kind != IntelligenceToolChoiceKind.None)
            {
                body["tools"] = new JsonArray(request.Tools.Select(tool => (JsonNode)new JsonObject
                {
                    ["type"] = "function",
                    ["function"] = new JsonObject { ["name"] = tool.Name, ["description"] = tool.Description, ["parameters"] = JsonNode.Parse(tool.InputSchema) }
                }).ToArray());
            }

            if (!string.IsNullOrWhiteSpace(request.AnswerSchema))
                body["format"] = Schema(request.AnswerSchema) ?? throw new ArgumentException("The answer's schema is not a JSON object.", nameof(request));

            return body.ToJsonString();
        }

        /// <summary>
        /// The response read from a whole answer.
        /// </summary>
        /// <param name="text">The answer.</param>
        /// <param name="limit">The output limit the request set.</param>
        /// <param name="label">The request's label.</param>
        /// <returns>The response.</returns>
        /// <exception cref="IntelligenceEnvelopeException">The answer could not be read.</exception>
        public static IntelligenceConversationResponse Response(string text, int limit, string? label)
        {
            try
            {
                using var document = JsonDocument.Parse(text);
                var root = document.RootElement;
                var message = root.GetProperty("message");
                var parts = new List<IntelligencePart>();
                if (String(message, "content") is { Length: > 0 } content)
                    parts.Add(new IntelligenceTextPart(content));

                var isBroken = false;
                foreach (var (id, name, arguments) in Calls(message, []))
                {
                    if (IntelligenceConversationCheck.IsWholeArguments(arguments))
                        parts.Add(new IntelligenceToolCallPart(id, name, arguments));
                    else
                        isBroken = true;
                }

                var usage = UsageOf(root);
                var thinking = String(message, "thinking") is { Length: > 0 } thoughts ? thoughts : null;
                return new IntelligenceConversationResponse
                {
                    Message = new IntelligenceMessage
                    {
                        Role = IntelligenceRole.Assistant, Parts = parts, Continuation = thinking, ContinuationProvider = thinking is null ? null : IntelligenceProviderOllama.PROVIDER_KEY
                    },
                    Stop = isBroken ? IntelligenceConversationStopKind.Incomplete : StopOf(String(root, "done_reason"), parts.Any(part => part is IntelligenceToolCallPart), usage, limit),
                    ModelId = String(root, "model") ?? string.Empty, Usage = usage
                };
            }
            catch (Exception exception) when (exception is JsonException or KeyNotFoundException or InvalidOperationException)
            {
                throw new IntelligenceEnvelopeException(label);
            }
        }

        /// <summary>
        /// The tool calls of a message, each with an id no other of the answer has.
        /// </summary>
        /// <param name="message">The message.</param>
        /// <param name="taken">The ids the answer's earlier calls have.</param>
        /// <returns>Each call's id, tool and arguments, as JSON.</returns>
        public static IEnumerable<(string Id, string Name, string Arguments)> Calls(JsonElement message, IEnumerable<string> taken)
        {
            if (!message.TryGetProperty("tool_calls", out var calls) || calls.ValueKind != JsonValueKind.Array)
                yield break;

            var ids = new HashSet<string>(taken, StringComparer.Ordinal);
            foreach (var call in calls.EnumerateArray())
            {
                var function = call.GetProperty("function");
                var id = String(call, "id") is { Length: > 0 } given && ids.Add(given) ? given : NewCallId(ids);
                yield return (id, String(function, "name") ?? string.Empty, function.TryGetProperty("arguments", out var arguments) ? arguments.GetRawText() : "{}");
            }
        }

        /// <summary>
        /// Why the model stopped. An answer cut before its limit was cut by the end of the context.
        /// </summary>
        /// <param name="reason">The server's reason.</param>
        /// <param name="hasCalls">Whether the model called tools.</param>
        /// <param name="usage">The tokens spent.</param>
        /// <param name="limit">The output limit the request set.</param>
        /// <returns>The reason.</returns>
        public static IntelligenceConversationStopKind StopOf(string? reason, bool hasCalls, IntelligenceUsage usage, int limit)
        {
            return reason switch
            {
                "stop" => hasCalls ? IntelligenceConversationStopKind.ToolCalls : IntelligenceConversationStopKind.Complete,
                LENGTH when usage.OutputTokens < limit => IntelligenceConversationStopKind.ContextFull,
                LENGTH => IntelligenceConversationStopKind.OutputLimit,
                _ => IntelligenceConversationStopKind.Incomplete
            };
        }

        /// <summary>
        /// The tokens of an answer: what is not counted is null. The input counts what was read from the cache too.
        /// </summary>
        /// <param name="root">The answer, or a stream's last line.</param>
        /// <returns>The tokens.</returns>
        public static IntelligenceUsage UsageOf(JsonElement root)
        {
            return new IntelligenceUsage
            {
                InputTokens = Count(root, "prompt_eval_count"), OutputTokens = Count(root, "eval_count"), CachedInputTokens = Count(root, "prompt_eval_cached_count")
            };
        }

        /// <summary>
        /// A string member, or null.
        /// </summary>
        /// <param name="element">The object.</param>
        /// <param name="name">The member.</param>
        /// <returns>The string; null for anything else.</returns>
        public static string? String(JsonElement element, string name)
        {
            return element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        }

        /// <summary>
        /// A count, or null.
        /// </summary>
        /// <param name="element">The object.</param>
        /// <param name="name">The member.</param>
        /// <returns>The count; null for anything else.</returns>
        public static int? Count(JsonElement element, string name)
        {
            return element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var count) && count.ValueKind == JsonValueKind.Number &&
                   count.TryGetInt32(out var number) && number >= 0 ? number : null;
        }

        private static JsonArray Messages(IntelligenceConversationRequest request)
        {
            var messages = new JsonArray();
            if (!string.IsNullOrWhiteSpace(request.Instructions))
                messages.Add(new JsonObject { ["role"] = "system", ["content"] = request.Instructions });

            // A model is given back its thinking of the turn it is in, between its tool calls, and not of the turns before.
            var turn = request.Messages.ToList().FindLastIndex(message => message.Role == IntelligenceRole.User);
            var tools = new Dictionary<string, string>(StringComparer.Ordinal);
            for (var index = 0; index < request.Messages.Count; index++)
            {
                var message = request.Messages[index];
                switch (message.Role)
                {
                    case IntelligenceRole.User:
                        messages.Add(Said("user", string.Join("\n\n", message.Parts.OfType<IntelligenceTextPart>().Select(part => part.Text)), message.Parts));
                        break;

                    case IntelligenceRole.Assistant:
                        foreach (var call in message.ToolCalls)
                            tools[call.CallId] = call.Name;

                        messages.Add(Assistant(message, index > turn));
                        break;

                    case IntelligenceRole.Tool:
                        foreach (var result in message.Parts.OfType<IntelligenceToolResultPart>())
                        {
                            var text = string.Concat(result.Content.OfType<IntelligenceTextPart>().Select(part => part.Text));
                            var answer = Said("tool", result.IsError ? ERROR_MARK + text : text, result.Content);
                            answer["tool_name"] = tools.GetValueOrDefault(result.CallId, string.Empty);
                            answer["tool_call_id"] = result.CallId;
                            messages.Add(answer);
                        }

                        break;
                }
            }

            return messages;
        }

        private static JsonObject Said(string role, string text, IEnumerable<IntelligencePart> parts)
        {
            var message = new JsonObject { ["role"] = role, ["content"] = text };
            var images = parts.OfType<IntelligenceImagePart>().Select(image => (JsonNode)JsonValue.Create(Convert.ToBase64String(image.Data))).ToArray();
            if (images.Length > 0)
                message["images"] = new JsonArray(images);

            return message;
        }

        private static JsonObject Assistant(IntelligenceMessage message, bool isThisTurn)
        {
            var assistant = new JsonObject { ["role"] = "assistant", ["content"] = message.Text };
            if (isThisTurn && message.ContinuationProvider == IntelligenceProviderOllama.PROVIDER_KEY && message.Continuation is { Length: > 0 } thinking)
                assistant["thinking"] = thinking;

            if (message.ToolCalls.Count > 0)
            {
                assistant["tool_calls"] = new JsonArray(message.ToolCalls.Select(call => (JsonNode)new JsonObject
                {
                    ["id"] = call.CallId, ["function"] = new JsonObject { ["name"] = call.Name, ["arguments"] = JsonNode.Parse(call.Arguments) }
                }).ToArray());
            }

            return assistant;
        }

        private static JsonObject? Schema(string text)
        {
            try
            {
                return JsonNode.Parse(text) as JsonObject;
            }
            catch (JsonException)
            {
                return null;
            }
        }

        private static string NewCallId(HashSet<string> taken)
        {
            var id = "call_" + Guid.NewGuid().ToString("N");
            taken.Add(id);
            return id;
        }

        #endregion
    }
}
