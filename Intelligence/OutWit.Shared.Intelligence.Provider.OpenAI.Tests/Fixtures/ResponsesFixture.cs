using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using OutWit.Shared.Intelligence.Providers;
using OutWit.Shared.Intelligence.Providers.Model;

namespace OutWit.Shared.Intelligence.Provider.OpenAI.Tests.Fixtures
{
    /// <summary>
    /// The Responses API's words: the items of an answer, an answer whole and as a stream, and the refusals; and a
    /// provider over a played server.
    /// </summary>
    internal static class ResponsesFixture
    {
        #region Constants

        public const string OPENAI = "https://api.openai.com/v1";

        public const string LOCAL = "http://lab-machine.local:8000/v1";

        public const string WEATHER = """{"type":"object","properties":{"city":{"type":"string"}},"required":["city"]}""";

        #endregion

        #region Functions

        public static string Reasoning(string encrypted)
        {
            return $$"""{"id":"rs_{{encrypted}}","type":"reasoning","summary":[],"encrypted_content":"{{encrypted}}"}""";
        }

        public static string Message(string text, string? phase = null, string type = "output_text")
        {
            var part = new JsonObject { ["type"] = type, [type == "refusal" ? "refusal" : "text"] = text };
            var item = new JsonObject { ["id"] = "msg_1", ["type"] = "message", ["status"] = "completed", ["role"] = "assistant", ["content"] = new JsonArray(part) };
            if (phase is not null)
                item["phase"] = phase;

            return item.ToJsonString();
        }

        public static string Call(string callId, string arguments, string status = "completed")
        {
            return new JsonObject { ["id"] = "fc_" + callId, ["type"] = "function_call", ["status"] = status, ["call_id"] = callId, ["name"] = "weather", ["arguments"] = arguments }.ToJsonString();
        }

        public static string Answer(params string[] items)
        {
            return Ended("completed", null, items);
        }

        public static string Ended(string status, string? reason, params string[] items)
        {
            var details = reason is null ? "null" : $$"""{"reason":"{{reason}}"}""";
            return $$$"""{"id":"resp_1","object":"response","status":"{{{status}}}","error":null,"incomplete_details":{{{details}}},"model":"observed-model","output":[{{{string.Join(',', items)}}}],"usage":{"input_tokens":285,"input_tokens_details":{"cached_tokens":200,"cache_write_tokens":60},"output_tokens":40,"output_tokens_details":{"reasoning_tokens":25},"total_tokens":325}}""";
        }

        public static string Error(string code, string? parameter = null)
        {
            return JsonSerializer.Serialize(new { error = new { message = "What the person asked: secret words.", type = "invalid_request_error", param = parameter, code } });
        }

        /// <summary>
        /// The events of an answer's items, each begun, told in two pieces where it has pieces, and ended; without the answer's end.
        /// </summary>
        public static List<string> Pieces(params string[] items)
        {
            List<string> events = ["""{"type":"response.created","response":{"status":"in_progress"}}""", """{"type":"response.in_progress","response":{"status":"in_progress"}}"""];
            for (var index = 0; index < items.Length; index++)
            {
                var item = JsonNode.Parse(items[index])!.AsObject();
                var begun = item.DeepClone().AsObject();
                var type = item["type"]!.GetValue<string>();
                if (type == "function_call")
                    begun["arguments"] = string.Empty;
                if (type == "message")
                    begun["content"] = new JsonArray();

                events.Add(Event("response.output_item.added", index, ("item", begun)));
                var (name, text) = type switch
                {
                    "function_call" => ("response.function_call_arguments.delta", item["arguments"]!.GetValue<string>()),
                    "message" when item["content"]![0]!["refusal"] is { } refusal => ("response.refusal.delta", refusal.GetValue<string>()),
                    "message" => ("response.output_text.delta", item["content"]![0]!["text"]!.GetValue<string>()),
                    _ => (string.Empty, string.Empty)
                };
                foreach (var piece in new[] { text[..(text.Length / 2)], text[(text.Length / 2)..] }.Where(piece => piece.Length > 0))
                    events.Add(Event(name, index, ("delta", JsonValue.Create(piece))));

                events.Add(Event("response.output_item.done", index, ("item", item)));
            }

            return events;
        }

        public static string Event(string type, int index, (string Name, JsonNode Value) more)
        {
            return new JsonObject { ["type"] = type, ["output_index"] = index, [more.Name] = more.Value }.ToJsonString();
        }

        /// <summary>
        /// The event that ends an answer.
        /// </summary>
        public static string End(string response)
        {
            var type = JsonNode.Parse(response)!["status"]!.GetValue<string>();
            return $$"""{"type":"response.{{type}}","response":{{response}}}""";
        }

        public static string Stream(params string[] items)
        {
            return Sse([.. Pieces(items), End(Answer(items))]);
        }

        public static string Sse(params string[] events)
        {
            var text = new StringBuilder();
            foreach (var item in events)
                text.Append("event: ").Append(JsonNode.Parse(item)!["type"]!.GetValue<string>()).Append("\ndata: ").Append(item).Append("\n\n");

            return text.ToString();
        }

        public static ChatServerFixture Server(params string[] answers)
        {
            var server = new ChatServerFixture();
            foreach (var answer in answers)
                server.Then(answer.StartsWith("""{"error":{""", StringComparison.Ordinal) ? HttpStatusCode.BadRequest : HttpStatusCode.OK, answer);

            return server;
        }

        public static IntelligenceProviderOpenAI Client(ChatServerFixture server, string baseUrl = OPENAI, bool isCached = true, LoggerFixture? logger = null)
        {
            return new IntelligenceProviderOpenAI(new IntelligenceConnection { BaseUrl = baseUrl, ModelId = "test-model", MaximumRetries = 0, IsPromptCached = isCached },
                new IntelligenceKeySourceFixed("test-api-key-not-real"), new HttpClient(server), logger, (_, _) => Task.CompletedTask, IntelligenceProviderOpenAI.MAXIMUM_RESPONSE_BYTES);
        }

        public static IntelligenceConversationRequest Turn(params IntelligenceMessage[] messages)
        {
            return new IntelligenceConversationRequest
            {
                Label = "chat", Instructions = "You answer about the weather.", Messages = messages.Length == 0 ? [IntelligenceMessage.User("Weather?")] : messages, MaximumOutputTokens = 500,
                Tools = [new IntelligenceToolDeclaration { Name = "weather", Description = "The weather in a city.", InputSchema = WEATHER }]
            };
        }

        public static async Task<List<IntelligenceStreamEvent>> Events(IntelligenceProviderOpenAI provider, IntelligenceConversationRequest request)
        {
            var events = new List<IntelligenceStreamEvent>();
            await foreach (var item in provider.StreamAsync(request))
                events.Add(item);

            return events;
        }

        /// <summary>
        /// A request's body as it was sent.
        /// </summary>
        public static JsonElement Sent(ChatServerFixture server, int index = 0)
        {
            return JsonDocument.Parse(server.Requests[index]).RootElement;
        }

        /// <summary>
        /// What each item of a request's input is: its type, or the role of a message without one.
        /// </summary>
        public static string[] Kinds(JsonElement sent)
        {
            return sent.GetProperty("input").EnumerateArray().Select(item => item.TryGetProperty("type", out var type) ? type.GetString()! : item.GetProperty("role").GetString()!).ToArray();
        }

        #endregion
    }
}
