using System.Net;
using System.Text;
using System.Text.Json;
using OutWit.Shared.Intelligence.Provider.Anthropic.Tests.Fixtures;
using OutWit.Shared.Intelligence.Providers;

namespace OutWit.Shared.Intelligence.Provider.Anthropic.Tests
{
    /// <summary>
    /// A conversation in the Messages API's words: a person's images, the model's thinking given back first and only to
    /// Claude, tool uses and their results (images too); an answer's tool uses read back whole, its thinking kept; a
    /// stream told event by event, its thinking gathered with its signature, ended by one completion or one failure.
    /// </summary>
    [TestFixture]
    public sealed class IntelligenceProviderAnthropicConversationTests
    {
        #region Constants

        private const string KEY = "test-key-not-real";
        private const string WEATHER = """{"type":"object","properties":{"city":{"type":"string"}},"required":["city"]}""";
        private const string THINKING = """[{"type":"thinking","thinking":"The user wants Haifa.","signature":"sig-1"}]""";

        #endregion

        #region Wire Tests

        [Test]
        public async Task AConversationGoesAsTheMessagesApiHasItTest()
        {
            var handler = new HttpMessageHandlerFixture { RawResponse = Answer("It is 21 °C.") };
            var call = new IntelligenceToolCallPart("toolu_1", "weather", """{"city":"Haifa"}""");
            var request = Turn(
                new IntelligenceMessage { Role = IntelligenceRole.User, Parts = [new IntelligenceTextPart("Weather here?"), new IntelligenceImagePart("image/png", [1, 2, 3])] },
                new IntelligenceMessage { Role = IntelligenceRole.Assistant, Parts = [call], Continuation = THINKING, ContinuationProvider = "anthropic" },
                IntelligenceMessage.Tools(new IntelligenceToolResultPart("toolu_1", [new IntelligenceTextPart("21 °C"), new IntelligenceImagePart("image/png", [9])], isError: true)));
            request.ToolChoice = IntelligenceToolChoice.REQUIRED;

            await Provider(handler).ConverseAsync(request);

            var body = JsonDocument.Parse(handler.RequestJson).RootElement;
            var messages = body.GetProperty("messages");
            Assert.Multiple(() =>
            {
                Assert.That(body.GetProperty("system").ToString(), Does.Contain("You answer about the weather."));
                Assert.That(messages[0].GetProperty("content")[1].GetProperty("source").GetProperty("data").GetString(), Is.EqualTo("AQID"));
                Assert.That(messages[1].GetProperty("content")[0].GetProperty("type").GetString(), Is.EqualTo("thinking"), "the thinking goes back first");
                Assert.That(messages[1].GetProperty("content")[0].GetProperty("signature").GetString(), Is.EqualTo("sig-1"));
                Assert.That(messages[1].GetProperty("content")[1].GetProperty("input").GetProperty("city").GetString(), Is.EqualTo("Haifa"));
                Assert.That(messages[2].GetProperty("role").GetString(), Is.EqualTo("user"));
                Assert.That(messages[2].GetProperty("content")[0].GetProperty("tool_use_id").GetString(), Is.EqualTo("toolu_1"));
                Assert.That(messages[2].GetProperty("content")[0].GetProperty("is_error").GetBoolean(), Is.True);
                Assert.That(messages[2].GetProperty("content")[0].GetProperty("content")[1].GetProperty("type").GetString(), Is.EqualTo("image"), "a tool's image goes to Claude");
                Assert.That(body.GetProperty("tools")[0].GetProperty("input_schema").GetProperty("required")[0].GetString(), Is.EqualTo("city"));
                Assert.That(body.GetProperty("tool_choice").GetProperty("type").GetString(), Is.EqualTo("any"));
            });
        }

        [Test]
        public async Task AnotherProvidersContinuationIsNeverSentTest()
        {
            var handler = new HttpMessageHandlerFixture { RawResponse = Answer("Done.") };
            var request = Turn(IntelligenceMessage.User("Hi"),
                new IntelligenceMessage { Role = IntelligenceRole.Assistant, Parts = [new IntelligenceTextPart("Hello.")], Continuation = THINKING, ContinuationProvider = "openai" },
                IntelligenceMessage.User("Again"));

            await Provider(handler).ConverseAsync(request);

            Assert.That(handler.RequestJson, Does.Not.Contain("sig-1"));
        }

        [Test]
        public async Task AnAnswersToolUsesAreReadAndItsThinkingKeptTest()
        {
            var handler = new HttpMessageHandlerFixture
            {
                RawResponse = JsonSerializer.Serialize(new
                {
                    model = "observed-claude-model", stop_reason = "tool_use",
                    content = new object[]
                    {
                        new { type = "thinking", thinking = "Two cities.", signature = "sig-2" },
                        new { type = "text", text = "Looking." },
                        new { type = "tool_use", id = "toolu_a", name = "weather", input = new { city = "Haifa" } },
                        new { type = "tool_use", id = "toolu_b", name = "weather", input = new { city = "Acre" } }
                    },
                    usage = new { input_tokens = 50, output_tokens = 20, cache_read_input_tokens = 10 }
                })
            };

            var response = await Provider(handler).ConverseAsync(Turn(IntelligenceMessage.User("Both?")));

            Assert.Multiple(() =>
            {
                Assert.That(response.Stop, Is.EqualTo(IntelligenceConversationStopKind.ToolCalls));
                Assert.That(response.Message.Text, Is.EqualTo("Looking."));
                Assert.That(response.Message.ToolCalls.Select(item => (item.CallId, item.Arguments)), Is.EqualTo(new[] { ("toolu_a", """{"city":"Haifa"}"""), ("toolu_b", """{"city":"Acre"}""") }));
                Assert.That(response.Message.ContinuationProvider, Is.EqualTo("anthropic"));
                Assert.That(response.Message.Continuation, Does.Contain("sig-2"));
                Assert.That((response.Usage.InputTokens, response.Usage.CachedInputTokens, response.Usage.ReasoningTokens), Is.EqualTo(((int?)50, (int?)10, (int?)null)));
            });
        }

        [Test]
        public void AFinalSchemaWithToolsIsRefusedBeforeAnythingIsSentTest()
        {
            var handler = new HttpMessageHandlerFixture();
            var request = Turn(IntelligenceMessage.User("Weather?"));
            request.AnswerSchema = WEATHER;

            Assert.That(Assert.ThrowsAsync<IntelligenceCapabilityException>(async () => await Provider(handler).ConverseAsync(request))!.Capability,
                Is.EqualTo(IntelligenceCapability.StructuredOutputWithTools));
            Assert.That(handler.Calls, Is.Zero);
        }

        #endregion

        #region Stream Tests

        [Test]
        public async Task AStreamIsToldEventByEventWithItsThinkingKeptWholeTest()
        {
            var handler = new HttpMessageHandlerFixture
            {
                ContentType = "text/event-stream",
                RawResponse = Sse(
                    ("message_start", """{"type":"message_start","message":{"id":"msg_1","type":"message","role":"assistant","model":"claude-sonnet-5-5","content":[],"stop_reason":null,"usage":{"input_tokens":30,"output_tokens":1}}}"""),
                    ("content_block_start", """{"type":"content_block_start","index":0,"content_block":{"type":"thinking","thinking":"","signature":""}}"""),
                    ("content_block_delta", """{"type":"content_block_delta","index":0,"delta":{"type":"thinking_delta","thinking":"Haifa, "}}"""),
                    ("content_block_delta", """{"type":"content_block_delta","index":0,"delta":{"type":"thinking_delta","thinking":"then weather."}}"""),
                    ("content_block_delta", """{"type":"content_block_delta","index":0,"delta":{"type":"signature_delta","signature":"sig-3"}}"""),
                    ("content_block_stop", """{"type":"content_block_stop","index":0}"""),
                    ("content_block_start", """{"type":"content_block_start","index":1,"content_block":{"type":"text","text":""}}"""),
                    ("content_block_delta", """{"type":"content_block_delta","index":1,"delta":{"type":"text_delta","text":"Looking."}}"""),
                    ("content_block_stop", """{"type":"content_block_stop","index":1}"""),
                    ("content_block_start", """{"type":"content_block_start","index":2,"content_block":{"type":"tool_use","id":"toolu_a","name":"weather","input":{}}}"""),
                    ("content_block_delta", """{"type":"content_block_delta","index":2,"delta":{"type":"input_json_delta","partial_json":"{\"ci"}}"""),
                    ("content_block_delta", """{"type":"content_block_delta","index":2,"delta":{"type":"input_json_delta","partial_json":"ty\":\"Haifa\"}"}}"""),
                    ("content_block_stop", """{"type":"content_block_stop","index":2}"""),
                    ("message_delta", """{"type":"message_delta","delta":{"stop_reason":"tool_use","stop_sequence":null},"usage":{"output_tokens":40}}"""),
                    ("message_stop", """{"type":"message_stop"}"""))
            };

            var events = await Events(Provider(handler), Turn(IntelligenceMessage.User("Weather?")));

            Assert.Multiple(() =>
            {
                Assert.That(events.Select(item => item.Kind), Is.EqualTo(new[]
                {
                    IntelligenceStreamEventKind.Started, IntelligenceStreamEventKind.UsageUpdated, IntelligenceStreamEventKind.TextDelta,
                    IntelligenceStreamEventKind.ToolCallStarted, IntelligenceStreamEventKind.ToolArgumentsDelta, IntelligenceStreamEventKind.ToolArgumentsDelta,
                    IntelligenceStreamEventKind.ToolCallCompleted, IntelligenceStreamEventKind.UsageUpdated, IntelligenceStreamEventKind.Completed
                }));
                var response = events[^1].Response!;
                Assert.That(response.Stop, Is.EqualTo(IntelligenceConversationStopKind.ToolCalls));
                Assert.That(response.Message.ToolCalls.Single().Arguments, Is.EqualTo("""{"city":"Haifa"}"""));
                Assert.That(response.Message.Continuation, Does.Contain("Haifa, then weather.").And.Contain("sig-3"), "the thinking gathered whole, with its signature");
                Assert.That((response.Usage.InputTokens, response.Usage.OutputTokens), Is.EqualTo(((int?)30, (int?)40)));
                Assert.That(JsonDocument.Parse(handler.RequestJson).RootElement.GetProperty("stream").GetBoolean(), Is.True);
            });
        }

        [Test]
        public async Task AStreamCutOffIsAFailureAndItsUseNeverCompletesTest()
        {
            var handler = new HttpMessageHandlerFixture
            {
                ContentType = "text/event-stream",
                RawResponse = Sse(
                    ("message_start", """{"type":"message_start","message":{"id":"msg_1","type":"message","role":"assistant","model":"claude-sonnet-5-5","content":[],"stop_reason":null,"usage":{"input_tokens":30,"output_tokens":1}}}"""),
                    ("content_block_start", """{"type":"content_block_start","index":0,"content_block":{"type":"tool_use","id":"toolu_a","name":"weather","input":{}}}"""),
                    ("content_block_delta", """{"type":"content_block_delta","index":0,"delta":{"type":"input_json_delta","partial_json":"{\"city\":\"Ha"}}"""))
            };

            var events = await Events(Provider(handler), Turn(IntelligenceMessage.User("Weather?")));

            Assert.Multiple(() =>
            {
                Assert.That((events[^1].Kind, events[^1].Error), Is.EqualTo((IntelligenceStreamEventKind.Failed, (IntelligenceTransportErrorCode?)IntelligenceTransportErrorCode.Network)));
                Assert.That(events.Any(item => item.Kind == IntelligenceStreamEventKind.ToolCallCompleted), Is.False);
            });
        }

        [Test]
        public void AStreamThatReachesNoAnswerThrowsAsATurnDoesTest()
        {
            var handler = new HttpMessageHandlerFixture { Status = HttpStatusCode.Unauthorized };

            var error = Assert.ThrowsAsync<IntelligenceTransportException>(async () => await Events(Provider(handler), Turn(IntelligenceMessage.User("Hi"))));

            Assert.That(error!.Code, Is.EqualTo(IntelligenceTransportErrorCode.AccessDenied));
        }

        [Test]
        public void ClaudeSaysWhatItIsKnownToDoTest()
        {
            var capabilities = Provider(new HttpMessageHandlerFixture()).Capabilities;

            Assert.Multiple(() =>
            {
                Assert.That(capabilities.Supports(IntelligenceCapability.ToolCalling), Is.True);
                Assert.That(capabilities.Supports(IntelligenceCapability.ImageToolResults), Is.True);
                Assert.That(capabilities.StateOf(IntelligenceCapability.StructuredOutputWithTools), Is.EqualTo(IntelligenceCapabilityState.Unsupported));
            });
        }

        #endregion

        #region Tools

        private static IntelligenceProviderAnthropic Provider(HttpMessageHandlerFixture handler)
        {
            var connection = new IntelligenceConnection { ModelId = "claude-sonnet-5-5", MaximumRetries = 0, RequestTimeout = TimeSpan.FromSeconds(30) };
            return new IntelligenceProviderAnthropic(connection, new KeySourceFixture(KEY), new HttpClient(handler));
        }

        private static IntelligenceConversationRequest Turn(params IntelligenceMessage[] messages)
        {
            return new IntelligenceConversationRequest
            {
                Label = "chat", Instructions = "You answer about the weather.", Messages = messages, MaximumOutputTokens = 1000,
                Tools = [new IntelligenceToolDeclaration { Name = "weather", Description = "The weather in a city.", InputSchema = WEATHER }]
            };
        }

        private static async Task<List<IntelligenceStreamEvent>> Events(IntelligenceProviderAnthropic provider, IntelligenceConversationRequest request)
        {
            var events = new List<IntelligenceStreamEvent>();
            await foreach (var item in provider.StreamAsync(request))
                events.Add(item);

            return events;
        }

        private static string Answer(string text)
        {
            return JsonSerializer.Serialize(new
            {
                model = "observed-claude-model", stop_reason = "end_turn", content = new[] { new { type = "text", text } },
                usage = new { input_tokens = 42, output_tokens = 17 }
            });
        }

        private static string Sse(params (string Event, string Data)[] events)
        {
            var text = new StringBuilder();
            foreach (var (name, data) in events)
                text.Append("event: ").Append(name).Append('\n').Append("data: ").Append(data).Append("\n\n");

            return text.ToString();
        }

        #endregion
    }
}
