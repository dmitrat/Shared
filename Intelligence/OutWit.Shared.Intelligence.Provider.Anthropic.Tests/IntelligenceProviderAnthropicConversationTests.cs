using System.Net;
using System.Text;
using System.Text.Json;
using OutWit.Shared.Intelligence.Provider.Anthropic.Tests.Fixtures;
using OutWit.Shared.Intelligence.Providers.Exceptions;
using OutWit.Shared.Intelligence.Providers.Model;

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
                IntelligenceMessage.Tools(new IntelligenceToolResultPart("toolu_1", [new IntelligenceTextPart("21 °C"), new IntelligenceImagePart("image/png", [9])], isError: true)),
                IntelligenceMessage.User("And tomorrow?"));
            request.ToolChoice = IntelligenceToolChoice.REQUIRED;

            await Provider(handler, "claude-sonnet-5").ConverseAsync(request);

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
                Assert.That(messages.GetArrayLength(), Is.EqualTo(3), "the person's words after the tools' answers are one turn with them");
                Assert.That(messages[2].GetProperty("content")[1].GetProperty("text").GetString(), Is.EqualTo("And tomorrow?"));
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
                    usage = new { input_tokens = 50, output_tokens = 20, cache_read_input_tokens = 10, output_tokens_details = new { thinking_tokens = 7 } }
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
                Assert.That((response.Usage.InputTokens, response.Usage.CachedInputTokens, response.Usage.ReasoningTokens), Is.EqualTo(((int?)60, (int?)10, (int?)7)), "every input token, the cached ones too");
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

        [Test]
        public async Task ThinkingGoesBackWhereItStoodTest()
        {
            var handler = new HttpMessageHandlerFixture
            {
                RawResponse = JsonSerializer.Serialize(new
                {
                    model = "observed-claude-model", stop_reason = "tool_use",
                    content = new object[]
                    {
                        new { type = "thinking", thinking = "First.", signature = "sig-a" },
                        new { type = "text", text = "Looking." },
                        new { type = "thinking", thinking = "Then.", signature = "sig-b" },
                        new { type = "tool_use", id = "toolu_a", name = "weather", input = new { city = "Haifa" } }
                    },
                    usage = new { input_tokens = 5, output_tokens = 5 }
                })
            };
            var provider = Provider(handler);
            var answer = await provider.ConverseAsync(Turn(IntelligenceMessage.User("Weather?")));
            handler.RawResponse = Answer("21 °C.");

            await provider.ConverseAsync(Turn(IntelligenceMessage.User("Weather?"), answer.Message,
                IntelligenceMessage.Tools(new IntelligenceToolResultPart("toolu_a", "21 °C"))));

            var sent = JsonDocument.Parse(handler.RequestJson).RootElement.GetProperty("messages")[1].GetProperty("content");
            Assert.That(sent.EnumerateArray().Select(block => block.GetProperty("type").GetString()), Is.EqualTo(new[] { "thinking", "text", "thinking", "tool_use" }));
            Assert.That(sent[2].GetProperty("signature").GetString(), Is.EqualTo("sig-b"));
        }

        [Test]
        public async Task AnEmptyTextIsNotSentTest()
        {
            var handler = new HttpMessageHandlerFixture { RawResponse = Answer("Fine.") };
            var request = Turn(IntelligenceMessage.User("Go"),
                new IntelligenceMessage { Role = IntelligenceRole.Assistant, Parts = [new IntelligenceTextPart(""), new IntelligenceToolCallPart("toolu_1", "weather", """{"city":"A"}""")] },
                IntelligenceMessage.Tools(new IntelligenceToolResultPart("toolu_1", "")));

            await Provider(handler).ConverseAsync(request);

            var messages = JsonDocument.Parse(handler.RequestJson).RootElement.GetProperty("messages");
            Assert.That(messages[1].GetProperty("content").GetArrayLength(), Is.EqualTo(1), "the model's empty text is left out");
            Assert.That(messages[2].GetProperty("content")[0].TryGetProperty("content", out _), Is.False, "an empty answer is a result without content");
        }

        // The latest generation refuses it whatever its thinking.
        [TestCase("claude-sonnet-5-5", IntelligenceReasoning.Default)]
        [TestCase("claude-sonnet-5-6", IntelligenceReasoning.Default)]
        [TestCase("claude-opus-5-5", IntelligenceReasoning.Default)]
        [TestCase("claude-opus-5-6", IntelligenceReasoning.High)]
        [TestCase("claude-fable-5-2", IntelligenceReasoning.Default)]
        [TestCase("claude-mythos-5-1-20261101", IntelligenceReasoning.Default)]
        public void AForcedChoiceOfAToolIsRefusedWhereTheModelTakesNoneTest(string model, IntelligenceReasoning reasoning)
        {
            var handler = new HttpMessageHandlerFixture();
            var request = Turn(IntelligenceMessage.User("Weather?"));
            request.ToolChoice = IntelligenceToolChoice.Specific("weather");
            request.Reasoning = reasoning;

            Assert.That(Assert.ThrowsAsync<IntelligenceCapabilityException>(async () => await Provider(handler, model).ConverseAsync(request))!.Capability,
                Is.EqualTo(IntelligenceCapability.ToolChoice));
            Assert.That(handler.Calls, Is.Zero);
        }

        [TestCase("claude-sonnet-5", IntelligenceReasoning.High)]
        [TestCase("claude-opus-5", IntelligenceReasoning.Default)]
        [TestCase("claude-fable-5", IntelligenceReasoning.Default)]
        [TestCase("claude-haiku-5-5", IntelligenceReasoning.Low)]
        public async Task AForcedChoiceOfAToolGoesWhereTheModelTakesOneTest(string model, IntelligenceReasoning reasoning)
        {
            var handler = new HttpMessageHandlerFixture { RawResponse = Answer("Hi.") };
            var request = Turn(IntelligenceMessage.User("Weather?"));
            request.ToolChoice = IntelligenceToolChoice.Specific("weather");
            request.Reasoning = reasoning;

            await Provider(handler, model).ConverseAsync(request);

            Assert.That(JsonDocument.Parse(handler.RequestJson).RootElement.GetProperty("tool_choice").GetProperty("name").GetString(), Is.EqualTo("weather"));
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
                Assert.That((response.Message.Parts.Count, response.Message.Text), Is.EqualTo((2, "Looking.")));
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
        public async Task TextOnEitherSideOfThinkingIsTwoPartsInAStreamTest()
        {
            var handler = new HttpMessageHandlerFixture
            {
                ContentType = "text/event-stream",
                RawResponse = Sse(
                    ("message_start", """{"type":"message_start","message":{"id":"msg_1","type":"message","role":"assistant","model":"claude-sonnet-5-5","content":[],"stop_reason":null,"usage":{"input_tokens":30,"output_tokens":1}}}"""),
                    ("content_block_start", """{"type":"content_block_start","index":0,"content_block":{"type":"text","text":"Before."}}"""),
                    ("content_block_stop", """{"type":"content_block_stop","index":0}"""),
                    ("content_block_start", """{"type":"content_block_start","index":1,"content_block":{"type":"thinking","thinking":"Hm.","signature":"sig-m"}}"""),
                    ("content_block_stop", """{"type":"content_block_stop","index":1}"""),
                    ("content_block_start", """{"type":"content_block_start","index":2,"content_block":{"type":"text","text":"After."}}"""),
                    ("content_block_stop", """{"type":"content_block_stop","index":2}"""),
                    ("message_delta", """{"type":"message_delta","delta":{"stop_reason":"end_turn","stop_sequence":null},"usage":{"output_tokens":4}}"""),
                    ("message_stop", """{"type":"message_stop"}"""))
            };

            var events = await Events(Provider(handler), Turn(IntelligenceMessage.User("Hi")));

            var message = events[^1].Response!.Message;
            Assert.That(message.Parts.OfType<IntelligenceTextPart>().Select(part => part.Text), Is.EqualTo(new[] { "Before.", "After." }));
            Assert.That(JsonDocument.Parse(message.Continuation!).RootElement[0].GetProperty("at").GetInt32(), Is.EqualTo(1), "the thinking stood after the first part");
        }

        [Test]
        public async Task AnErrorSaidInsideAStreamIsAFailureOfItsKindTest()
        {
            var handler = new HttpMessageHandlerFixture
            {
                ContentType = "text/event-stream",
                RawResponse = Sse(
                    ("message_start", """{"type":"message_start","message":{"id":"msg_1","type":"message","role":"assistant","model":"claude-sonnet-5-5","content":[],"stop_reason":null,"usage":{"input_tokens":30,"output_tokens":1}}}"""),
                    ("error", """{"type":"error","error":{"type":"overloaded_error","message":"Overloaded"}}"""))
            };

            var events = await Events(Provider(handler), Turn(IntelligenceMessage.User("Hi")));

            Assert.That((events[^1].Kind, events[^1].Error), Is.EqualTo((IntelligenceStreamEventKind.Failed, (IntelligenceTransportErrorCode?)IntelligenceTransportErrorCode.Unavailable)));
        }

        [Test]
        public async Task AStreamEventThatCannotBeReadEndsTheAnswerTest()
        {
            var handler = new HttpMessageHandlerFixture
            {
                ContentType = "text/event-stream",
                RawResponse = Sse(
                    ("message_start", """{"type":"message_start","message":{"id":"msg_1","type":"message","role":"assistant","model":"claude-sonnet-5-5","content":[],"stop_reason":null,"usage":{"input_tokens":30,"output_tokens":1}}}"""),
                    ("content_block_start", """{"type":"content_block_start","index":0}"""))
            };

            var events = await Events(Provider(handler), Turn(IntelligenceMessage.User("Hi")));

            Assert.That((events[^1].Kind, events[^1].Error), Is.EqualTo((IntelligenceStreamEventKind.Failed, (IntelligenceTransportErrorCode?)null)));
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
                Assert.That(capabilities.StateOf(IntelligenceCapability.ToolChoice), Is.EqualTo(IntelligenceCapabilityState.Unsupported), "Sonnet 5.5 thinks");
                Assert.That(Provider(new HttpMessageHandlerFixture(), "claude-sonnet-5").Capabilities.Supports(IntelligenceCapability.ToolChoice), Is.True);
            });
        }

        #endregion

        #region Stream Edge Tests

        [Test]
        public async Task TwoTextsInARowStayTwoPartsInAStreamTest()
        {
            var handler = new HttpMessageHandlerFixture
            {
                ContentType = "text/event-stream",
                RawResponse = Sse(
                    ("message_start", """{"type":"message_start","message":{"id":"msg_1","type":"message","role":"assistant","model":"claude-opus-5-6","content":[],"stop_reason":null,"usage":{"input_tokens":30,"output_tokens":1}}}"""),
                    ("content_block_start", """{"type":"content_block_start","index":0,"content_block":{"type":"text","text":""}}"""),
                    ("content_block_delta", """{"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"One."}}"""),
                    ("content_block_stop", """{"type":"content_block_stop","index":0}"""),
                    ("content_block_start", """{"type":"content_block_start","index":1,"content_block":{"type":"text","text":""}}"""),
                    ("content_block_delta", """{"type":"content_block_delta","index":1,"delta":{"type":"text_delta","text":"Two."}}"""),
                    ("content_block_stop", """{"type":"content_block_stop","index":1}"""),
                    ("message_delta", """{"type":"message_delta","delta":{"stop_reason":"end_turn","stop_sequence":null},"usage":{"output_tokens":4}}"""),
                    ("message_stop", """{"type":"message_stop"}"""))
            };

            var events = await Events(Provider(handler), Turn(IntelligenceMessage.User("Hi")));

            Assert.That(events[^1].Response!.Message.Parts.OfType<IntelligenceTextPart>().Select(part => part.Text), Is.EqualTo(new[] { "One.", "Two." }),
                "joined, they would go back as a message the model did not write");
        }

        [Test]
        public async Task TwoToolUsesWithOneIdNeverMergeTest()
        {
            var handler = new HttpMessageHandlerFixture
            {
                ContentType = "text/event-stream",
                RawResponse = Sse(
                    ("message_start", """{"type":"message_start","message":{"id":"msg_1","type":"message","role":"assistant","model":"claude-sonnet-5-5","content":[],"stop_reason":null,"usage":{"input_tokens":30,"output_tokens":1}}}"""),
                    ("content_block_start", """{"type":"content_block_start","index":0,"content_block":{"type":"tool_use","id":"toolu_dup","name":"weather","input":{}}}"""),
                    ("content_block_delta", """{"type":"content_block_delta","index":0,"delta":{"type":"input_json_delta","partial_json":"{\"city\":\"A\"}"}}"""),
                    ("content_block_stop", """{"type":"content_block_stop","index":0}"""),
                    ("content_block_start", """{"type":"content_block_start","index":1,"content_block":{"type":"tool_use","id":"toolu_dup","name":"weather","input":{}}}"""),
                    ("content_block_delta", """{"type":"content_block_delta","index":1,"delta":{"type":"input_json_delta","partial_json":"{\"city\":\"B\"}"}}"""),
                    ("content_block_stop", """{"type":"content_block_stop","index":1}"""),
                    ("message_delta", """{"type":"message_delta","delta":{"stop_reason":"tool_use","stop_sequence":null},"usage":{"output_tokens":40}}"""),
                    ("message_stop", """{"type":"message_stop"}"""))
            };

            var events = await Events(Provider(handler), Turn(IntelligenceMessage.User("Weather?")));

            var calls = events[^1].Response!.Message.ToolCalls;
            Assert.That(calls.Select(call => call.Arguments), Is.EqualTo(new[] { """{"city":"A"}""", """{"city":"B"}""" }));
            Assert.That(calls.Select(call => call.CallId).Distinct().Count(), Is.EqualTo(2));
        }

        [Test]
        public async Task AToolUseWhoseInputCameWholeAtItsStartHasItTest()
        {
            var handler = new HttpMessageHandlerFixture
            {
                ContentType = "text/event-stream",
                RawResponse = Sse(
                    ("message_start", """{"type":"message_start","message":{"id":"msg_1","type":"message","role":"assistant","model":"claude-sonnet-5-5","content":[],"stop_reason":null,"usage":{"input_tokens":30,"output_tokens":1}}}"""),
                    ("content_block_start", """{"type":"content_block_start","index":0,"content_block":{"type":"tool_use","id":"toolu_a","name":"weather","input":{"city":"Haifa"}}}"""),
                    ("content_block_stop", """{"type":"content_block_stop","index":0}"""),
                    ("message_delta", """{"type":"message_delta","delta":{"stop_reason":"tool_use","stop_sequence":null},"usage":{"output_tokens":40}}"""),
                    ("message_stop", """{"type":"message_stop"}"""))
            };

            var events = await Events(Provider(handler), Turn(IntelligenceMessage.User("Weather?")));

            Assert.That(events[^1].Response!.Message.ToolCalls.Single().Arguments, Is.EqualTo("""{"city":"Haifa"}"""));
        }

        #endregion

        #region Tools

        private static IntelligenceProviderAnthropic Provider(HttpMessageHandlerFixture handler, string model = "claude-sonnet-5-5")
        {
            var connection = new IntelligenceConnection { ModelId = model, MaximumRetries = 0, RequestTimeout = TimeSpan.FromSeconds(30) };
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
