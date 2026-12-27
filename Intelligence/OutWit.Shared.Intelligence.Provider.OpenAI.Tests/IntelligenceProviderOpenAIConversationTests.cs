using System.Net;
using System.Text;
using System.Text.Json;
using OutWit.Shared.Intelligence.Provider.OpenAI.Tests.Fixtures;
using OutWit.Shared.Intelligence.Providers;
using OutWit.Shared.Intelligence.Providers.Exceptions;
using OutWit.Shared.Intelligence.Providers.Model;

namespace OutWit.Shared.Intelligence.Provider.OpenAI.Tests
{
    /// <summary>
    /// A conversation in Chat Completions' words: messages, images, tool calls and their answers as the protocol has them;
    /// an answer's calls read back whole or not at all; a stream told event by event, ended by one completion or one
    /// failure, a call whole only when its arguments are; and what the endpoint cannot do refused before anything is sent.
    /// </summary>
    [TestFixture]
    public sealed class IntelligenceProviderOpenAIConversationTests
    {
        #region Constants

        private const string KEY = "test-api-key-not-real";
        private const string LOCAL = "http://lab-machine.local:11434/v1/";
        private const string OPENAI = "https://api.openai.com/v1";
        private const string WEATHER = """{"type":"object","properties":{"city":{"type":"string"}},"required":["city"]}""";

        #endregion

        #region Wire Tests

        [Test]
        public async Task AConversationGoesAsTheProtocolHasItTest()
        {
            var server = new ChatServerFixture().Then(HttpStatusCode.OK, Answer("It is 21 °C in Haifa."));
            var request = Turn(
                IntelligenceMessage.User("What is the weather in Haifa?"),
                Assistant("Let me look.", new IntelligenceToolCallPart("call_1", "weather", """{"city":"Haifa"}""")),
                IntelligenceMessage.Tools(new IntelligenceToolResultPart("call_1", "21 °C"), new IntelligenceToolResultPart("call_2", "no station", isError: true)));
            request.Messages = [request.Messages[0], Assistant("Let me look.", new IntelligenceToolCallPart("call_1", "weather", """{"city":"Haifa"}"""),
                new IntelligenceToolCallPart("call_2", "weather", """{"city":"Acre"}""")), request.Messages[2]];

            await Provider(server, LOCAL).ConverseAsync(request);

            var body = JsonDocument.Parse(server.RequestJson).RootElement;
            var messages = body.GetProperty("messages");
            Assert.Multiple(() =>
            {
                Assert.That(messages[0].GetProperty("role").GetString(), Is.EqualTo("system"));
                Assert.That(messages[1].GetProperty("content").GetString(), Is.EqualTo("What is the weather in Haifa?"));
                Assert.That(messages[2].GetProperty("content").GetString(), Is.EqualTo("Let me look."));
                Assert.That(messages[2].GetProperty("tool_calls")[1].GetProperty("function").GetProperty("arguments").GetString(), Is.EqualTo("""{"city":"Acre"}"""));
                Assert.That(messages[3].GetProperty("role").GetString(), Is.EqualTo("tool"));
                Assert.That(messages[3].GetProperty("tool_call_id").GetString(), Is.EqualTo("call_1"));
                Assert.That(messages[4].GetProperty("content").GetString(), Is.EqualTo("[error] no station"));
                Assert.That(body.GetProperty("tools")[0].GetProperty("function").GetProperty("name").GetString(), Is.EqualTo("weather"));
                Assert.That(body.GetProperty("tool_choice").GetString(), Is.EqualTo("auto"));
                Assert.That(body.GetProperty("stream").GetBoolean(), Is.False);
            });
        }

        [Test]
        public async Task AnImageGoesAsDataAndAChoiceAsTheProtocolNamesItTest()
        {
            var server = new ChatServerFixture().Then(HttpStatusCode.OK, Answer("A plot."));
            var request = Turn(new IntelligenceMessage { Role = IntelligenceRole.User, Parts = [new IntelligenceTextPart("What is this?"), new IntelligenceImagePart("image/png", [1, 2, 3])] });
            request.ToolChoice = IntelligenceToolChoice.Specific("weather");

            await Provider(server, LOCAL).ConverseAsync(request);

            var body = JsonDocument.Parse(server.RequestJson).RootElement;
            Assert.Multiple(() =>
            {
                Assert.That(body.GetProperty("messages")[1].GetProperty("content")[1].GetProperty("image_url").GetProperty("url").GetString(), Is.EqualTo("data:image/png;base64,AQID"));
                Assert.That(body.GetProperty("tool_choice").GetProperty("function").GetProperty("name").GetString(), Is.EqualTo("weather"));
            });
        }

        [Test]
        public async Task AnAnswersCallsAreReadInOrderWithItsTokensTest()
        {
            var server = new ChatServerFixture().Then(HttpStatusCode.OK, Calls("tool_calls", ("call_a", "weather", """{"city":"Haifa"}"""), ("call_b", "weather", """{"city":"Acre"}""")));

            var response = await Provider(server, LOCAL).ConverseAsync(Turn(IntelligenceMessage.User("Weather in both?")));

            Assert.Multiple(() =>
            {
                Assert.That(response.Stop, Is.EqualTo(IntelligenceConversationStopKind.ToolCalls));
                Assert.That(response.Message.ToolCalls.Select(call => (call.CallId, call.Arguments)), Is.EqualTo(new[] { ("call_a", """{"city":"Haifa"}"""), ("call_b", """{"city":"Acre"}""") }));
                Assert.That((response.Usage.InputTokens, response.Usage.OutputTokens, response.Usage.CachedInputTokens, response.Usage.ReasoningTokens), Is.EqualTo(((int?)42, (int?)17, (int?)8, (int?)null)),
                    "a count the service did not give is unknown, not zero");
            });
        }

        [Test]
        public async Task ACallWithoutAnIdGetsOneOfItsOwnTest()
        {
            var server = new ChatServerFixture().Then(HttpStatusCode.OK, Calls("tool_calls", ("", "weather", """{"city":"Haifa"}"""), ("", "weather", """{"city":"Acre"}""")));

            var response = await Provider(server, LOCAL).ConverseAsync(Turn(IntelligenceMessage.User("Weather in both?")));

            var ids = response.Message.ToolCalls.Select(call => call.CallId).ToList();
            Assert.That(ids, Is.All.StartsWith("call_"));
            Assert.That(ids.Distinct().Count(), Is.EqualTo(2));
        }

        [Test]
        public async Task ACallWhoseArgumentsAreNotWholeIsNeverHandedOnTest()
        {
            var server = new ChatServerFixture().Then(HttpStatusCode.OK, Calls("tool_calls", ("call_a", "weather", """{"city":"Hai"""), ("call_b", "weather", """{"city":"Acre"}""")));

            var response = await Provider(server, LOCAL).ConverseAsync(Turn(IntelligenceMessage.User("Weather?")));

            Assert.That(response.Message.ToolCalls.Select(call => call.CallId), Is.EqualTo(new[] { "call_b" }));
            Assert.That(response.Stop, Is.EqualTo(IntelligenceConversationStopKind.Incomplete));
        }

        #endregion

        #region Refusal Tests

        [Test]
        public void WhatTheEndpointCannotDoIsRefusedBeforeAnythingIsSentTest()
        {
            var server = new ChatServerFixture();
            var image = Turn(IntelligenceMessage.User("Plot?"), Assistant("", new IntelligenceToolCallPart("c1", "weather", "{}")),
                IntelligenceMessage.Tools(new IntelligenceToolResultPart("c1", [new IntelligenceImagePart("image/png", [1])])));
            var both = Turn(IntelligenceMessage.User("Weather?"));
            both.AnswerSchema = WEATHER;

            Assert.Multiple(() =>
            {
                Assert.That(Assert.ThrowsAsync<IntelligenceCapabilityException>(async () => await Provider(server, LOCAL).ConverseAsync(image))!.Capability,
                    Is.EqualTo(IntelligenceCapability.ImageToolResults));
                Assert.That(Assert.ThrowsAsync<IntelligenceCapabilityException>(async () => await Provider(server, LOCAL).ConverseAsync(both))!.Capability,
                    Is.EqualTo(IntelligenceCapability.StructuredOutputWithTools));
                Assert.That(Assert.ThrowsAsync<IntelligenceCapabilityException>(async () => await Provider(server, LOCAL).ConverseAsync(
                    new IntelligenceConversationRequest { Messages = [IntelligenceMessage.User("Hi")], MaximumOutputTokens = 10, IsCompaction = true }))!.Capability,
                    Is.EqualTo(IntelligenceCapability.Compaction));
                Assert.That(server.Calls, Is.Zero);
            });
        }

        [Test]
        public void AConversationNotWellFormedIsNeverSentTest()
        {
            var server = new ChatServerFixture();
            var stranger = Turn(IntelligenceMessage.User("Weather?"), Assistant("", new IntelligenceToolCallPart("c1", "weather", "{}")),
                IntelligenceMessage.Tools(new IntelligenceToolResultPart("c9", "21 °C")));

            var error = Assert.ThrowsAsync<ArgumentException>(async () => await Provider(server, LOCAL).ConverseAsync(stranger));

            Assert.That(error!.Message, Does.Contain("answers the call 'c9', which the message before it did not make"));
            Assert.That(server.Calls, Is.Zero);
        }

        [Test]
        public async Task OpenAIsOwnServiceIsAskedForNoThinkingWithTheLeastItsModelTakesTest()
        {
            var server = new ChatServerFixture().Then(HttpStatusCode.BadRequest, "{}").Then(HttpStatusCode.OK, Answer("Done."));
            var request = Turn(IntelligenceMessage.User("Hi"));
            request.Reasoning = IntelligenceReasoning.None;

            var response = await Provider(server, OPENAI).ConverseAsync(request);

            Assert.That(server.Requests.Select(json => JsonDocument.Parse(json).RootElement.GetProperty("reasoning_effort").GetString()), Is.EqualTo(new[] { "none", "minimal" }));
            Assert.That(response.Message.Text, Is.EqualTo("Done."));
        }

        [Test]
        public void TheEndpointSaysWhatItIsKnownToDoTest()
        {
            var own = Provider(new ChatServerFixture(), OPENAI).Capabilities;
            var local = Provider(new ChatServerFixture(), LOCAL).Capabilities;

            Assert.Multiple(() =>
            {
                Assert.That(own.Supports(IntelligenceCapability.ToolCalling), Is.True);
                Assert.That(local.StateOf(IntelligenceCapability.ToolCalling), Is.EqualTo(IntelligenceCapabilityState.Unknown), "a compatible server proves nothing by its protocol");
                Assert.That(local.StateOf(IntelligenceCapability.ImageToolResults), Is.EqualTo(IntelligenceCapabilityState.Unsupported));
                Assert.That(own.SourceOf(IntelligenceCapability.ToolCalling), Is.EqualTo(IntelligenceCapabilitySource.AdapterKnown));
            });
        }

        #endregion

        #region Stream Tests

        [Test]
        public async Task AStreamIsToldEventByEventAndEndsWithItsResponseTest()
        {
            var server = new ChatServerFixture().Then(HttpStatusCode.OK, Sse(
                """{"model":"m1","choices":[{"index":0,"delta":{"content":"Let me "}}]}""",
                """{"model":"m1","choices":[{"index":0,"delta":{"content":"look."}}]}""",
                """{"model":"m1","choices":[{"index":0,"delta":{"tool_calls":[{"index":0,"id":"call_a","function":{"name":"weather","arguments":"{\"ci"}}]}}]}""",
                """{"model":"m1","choices":[{"index":0,"delta":{"tool_calls":[{"index":0,"function":{"arguments":"ty\":\"Haifa\"}"}}]}}]}""",
                """{"model":"m1","choices":[{"index":0,"delta":{},"finish_reason":"tool_calls"}]}""",
                """{"model":"m1","choices":[],"usage":{"prompt_tokens":30,"completion_tokens":12}}""",
                "[DONE]"));

            var events = await Events(Provider(server, LOCAL), Turn(IntelligenceMessage.User("Weather?")));

            Assert.Multiple(() =>
            {
                Assert.That(events.Select(item => item.Kind), Is.EqualTo(new[]
                {
                    IntelligenceStreamEventKind.Started, IntelligenceStreamEventKind.TextDelta, IntelligenceStreamEventKind.TextDelta,
                    IntelligenceStreamEventKind.ToolCallStarted, IntelligenceStreamEventKind.ToolArgumentsDelta, IntelligenceStreamEventKind.ToolArgumentsDelta,
                    IntelligenceStreamEventKind.UsageUpdated, IntelligenceStreamEventKind.ToolCallCompleted, IntelligenceStreamEventKind.Completed
                }));
                Assert.That(events.Select(item => item.Sequence), Is.EqualTo(Enumerable.Range(0, events.Count).Select(index => (long)index)));
                var response = events[^1].Response!;
                Assert.That(response.Stop, Is.EqualTo(IntelligenceConversationStopKind.ToolCalls));
                Assert.That(response.Message.Text, Is.EqualTo("Let me look."));
                Assert.That(response.Message.ToolCalls.Single().Arguments, Is.EqualTo("""{"city":"Haifa"}"""), "the fragments gathered");
                Assert.That((response.ModelId, response.Usage.InputTokens), Is.EqualTo(("m1", (int?)30)));
                Assert.That(JsonDocument.Parse(server.RequestJson).RootElement.GetProperty("stream").GetBoolean(), Is.True);
            });
        }

        [Test]
        public async Task AStreamCutOffIsAFailureAndItsCallNeverCompletesTest()
        {
            var server = new ChatServerFixture().Then(HttpStatusCode.OK, Sse(
                """{"choices":[{"index":0,"delta":{"tool_calls":[{"index":0,"id":"call_a","function":{"name":"weather","arguments":"{\"city\":\"Ha"}}]}}]}"""));

            var events = await Events(Provider(server, LOCAL), Turn(IntelligenceMessage.User("Weather?")));

            Assert.Multiple(() =>
            {
                Assert.That(events[^1].Kind, Is.EqualTo(IntelligenceStreamEventKind.Failed));
                Assert.That(events[^1].Error, Is.EqualTo(IntelligenceTransportErrorCode.Network));
                Assert.That(events.Any(item => item.Kind == IntelligenceStreamEventKind.ToolCallCompleted), Is.False);
                Assert.That(events.Count(item => item.Kind is IntelligenceStreamEventKind.Completed or IntelligenceStreamEventKind.Failed), Is.EqualTo(1));
            });
        }

        [Test]
        public async Task AStreamThatEndsWithACallNotWholeLeavesItOutTest()
        {
            var server = new ChatServerFixture().Then(HttpStatusCode.OK, Sse(
                """{"choices":[{"index":0,"delta":{"tool_calls":[{"index":0,"id":"call_a","function":{"name":"weather","arguments":"{\"city\":"}}]}}]}""",
                """{"choices":[{"index":0,"delta":{},"finish_reason":"tool_calls"}]}""",
                "[DONE]"));

            var events = await Events(Provider(server, LOCAL), Turn(IntelligenceMessage.User("Weather?")));

            Assert.That(events.Any(item => item.Kind == IntelligenceStreamEventKind.ToolCallCompleted), Is.False);
            Assert.That(events[^1].Response!.Stop, Is.EqualTo(IntelligenceConversationStopKind.Incomplete));
            Assert.That(events[^1].Response!.Message.ToolCalls, Is.Empty);
        }

        [Test]
        public async Task AStreamIsAskedAgainOnlyBeforeItsAnswerBeganTest()
        {
            var server = new ChatServerFixture().Then(HttpStatusCode.ServiceUnavailable, "{}").Then(HttpStatusCode.OK, Sse(
                """{"choices":[{"index":0,"delta":{"content":"Hi"},"finish_reason":"stop"}]}""", "[DONE]"));

            var events = await Events(Provider(server, LOCAL), Turn(IntelligenceMessage.User("Hi")));

            Assert.Multiple(() =>
            {
                Assert.That(server.Calls, Is.EqualTo(2));
                Assert.That(events.Count(item => item.Kind == IntelligenceStreamEventKind.Started), Is.EqualTo(1));
                Assert.That(events[^1].Response!.Message.Text, Is.EqualTo("Hi"));
            });
        }

        [TestCase("""{"error":{"message":"no"}}""", IntelligenceTransportErrorCode.Rejected)]
        [TestCase("""{"error":{"type":"server_error","message":"overloaded"}}""", IntelligenceTransportErrorCode.Unavailable)]
        [TestCase("""{"error":{"code":"rate_limit_exceeded","message":"slow down"}}""", IntelligenceTransportErrorCode.Throttled)]
        public async Task AStreamThatSaysItFailedIsAFailureOfItsKindTest(string chunk, IntelligenceTransportErrorCode code)
        {
            var server = new ChatServerFixture().Then(HttpStatusCode.OK, Sse(chunk));

            var events = await Events(Provider(server, LOCAL), Turn(IntelligenceMessage.User("Hi")));

            Assert.That((events[^1].Kind, events[^1].Error), Is.EqualTo((IntelligenceStreamEventKind.Failed, (IntelligenceTransportErrorCode?)code)));
        }

        [Test]
        public async Task AStreamedCallWithoutAnIdGetsOneOfItsOwnTest()
        {
            var server = new ChatServerFixture().Then(HttpStatusCode.OK, Sse(
                """{"model":"m","choices":[{"index":0,"delta":{"tool_calls":[{"index":0,"function":{"name":"weather","arguments":"{\"city\":\"Haifa\"}"}}]}}]}""",
                """{"model":"m","choices":[{"index":0,"delta":{},"finish_reason":"tool_calls"}]}""",
                "[DONE]"));

            var events = await Events(Provider(server, LOCAL), Turn(IntelligenceMessage.User("Hi")));

            Assert.That(events[^1].Response!.Message.ToolCalls.Single().CallId, Does.StartWith("call_").And.Length.GreaterThan(10), "not the index, which a next answer would repeat");
        }

        [Test]
        public async Task AStreamThatCannotBeReadIsAFailureWithoutACategoryTest()
        {
            var server = new ChatServerFixture().Then(HttpStatusCode.OK, Sse("{ not json"));

            var events = await Events(Provider(server, LOCAL), Turn(IntelligenceMessage.User("Hi")));

            Assert.That((events[^1].Kind, events[^1].Error), Is.EqualTo((IntelligenceStreamEventKind.Failed, (IntelligenceTransportErrorCode?)null)));
        }

        #endregion

        #region Stream Edge Tests

        [Test]
        public async Task AStreamedRefusalIsARefusalAsInAWholeAnswerTest()
        {
            var streamed = new ChatServerFixture().Then(HttpStatusCode.OK, Sse(
                """{"model":"m","choices":[{"index":0,"delta":{"refusal":"I can't "}}]}""",
                """{"model":"m","choices":[{"index":0,"delta":{"refusal":"help with that."}}]}""",
                """{"model":"m","choices":[{"index":0,"delta":{},"finish_reason":"stop"}]}""",
                "[DONE]"));
            var whole = new ChatServerFixture().Then(HttpStatusCode.OK, ChatServerFixture.Answer(content: null, refusal: "I can't help with that."));

            var events = await Events(Provider(streamed, LOCAL), Turn(IntelligenceMessage.User("Hi")));
            var answered = await Provider(whole, LOCAL).ConverseAsync(Turn(IntelligenceMessage.User("Hi")));

            Assert.That(events[^1].Response!.Stop, Is.EqualTo(IntelligenceConversationStopKind.Refused));
            Assert.That(events[^1].Response!.Stop, Is.EqualTo(answered.Stop), "a stream and a whole answer end alike");
        }

        [Test]
        public async Task ACallWhoseNameComesLaterIsNamedTest()
        {
            var server = new ChatServerFixture().Then(HttpStatusCode.OK, Sse(
                """{"model":"m","choices":[{"index":0,"delta":{"tool_calls":[{"index":0,"id":"call_a","function":{"arguments":"{\"city\""}}]}}]}""",
                """{"model":"m","choices":[{"index":0,"delta":{"tool_calls":[{"index":0,"function":{"name":"weather","arguments":":\"Haifa\"}"}}]}}]}""",
                """{"model":"m","choices":[{"index":0,"delta":{},"finish_reason":"tool_calls"}]}""",
                "[DONE]"));

            var events = await Events(Provider(server, LOCAL), Turn(IntelligenceMessage.User("Weather?")));

            var call = events[^1].Response!.Message.ToolCalls.Single();
            Assert.That((call.Name, call.Arguments), Is.EqualTo(("weather", """{"city":"Haifa"}""")));
        }

        [Test]
        public async Task TwoCallsWithOneIdNeverMergeTest()
        {
            var server = new ChatServerFixture().Then(HttpStatusCode.OK, Sse(
                """{"model":"m","choices":[{"index":0,"delta":{"tool_calls":[{"index":0,"id":"dup","function":{"name":"weather","arguments":"{\"city\":\"A\"}"}}]}}]}""",
                """{"model":"m","choices":[{"index":0,"delta":{"tool_calls":[{"index":1,"id":"dup","function":{"name":"weather","arguments":"{\"city\":\"B\"}"}}]}}]}""",
                """{"model":"m","choices":[{"index":0,"delta":{},"finish_reason":"tool_calls"}]}""",
                "[DONE]"));

            var events = await Events(Provider(server, LOCAL), Turn(IntelligenceMessage.User("Weather?")));

            var calls = events[^1].Response!.Message.ToolCalls;
            Assert.That(calls.Select(call => call.Arguments), Is.EqualTo(new[] { """{"city":"A"}""", """{"city":"B"}""" }));
            Assert.That(calls.Select(call => call.CallId).Distinct().Count(), Is.EqualTo(2));
        }

        [Test]
        public async Task AStreamIsBoundedByTheBytesThatCameTest()
        {
            // Every letter two bytes on the wire: the text is under the bound, its bytes over it.
            var letters = new string('א', 400);
            var server = new ChatServerFixture().Then(HttpStatusCode.OK, Sse(
                $$$"""{"model":"m","choices":[{"index":0,"delta":{"content":"{{{letters}}}"}}]}""",
                """{"model":"m","choices":[{"index":0,"delta":{},"finish_reason":"stop"}]}""",
                "[DONE]"));
            var provider = new IntelligenceProviderOpenAI(new IntelligenceConnection { BaseUrl = LOCAL, ModelId = "test-model", MaximumRetries = 0 },
                new IntelligenceKeySourceFixed(KEY), new HttpClient(server), null, (_, _) => Task.CompletedTask, 600);

            var events = await Events(provider, Turn(IntelligenceMessage.User("Hi")));

            Assert.That(events[^1].Kind, Is.EqualTo(IntelligenceStreamEventKind.Failed));
        }

        #endregion

        #region Tools

        private static IntelligenceProviderOpenAI Provider(ChatServerFixture server, string baseUrl)
        {
            return new IntelligenceProviderOpenAI(new IntelligenceConnection { BaseUrl = baseUrl, ModelId = "test-model", MaximumRetries = 2 },
                new IntelligenceKeySourceFixed(KEY), new HttpClient(server), null, (_, _) => Task.CompletedTask, IntelligenceProviderOpenAI.MAXIMUM_RESPONSE_BYTES);
        }

        private static IntelligenceConversationRequest Turn(params IntelligenceMessage[] messages)
        {
            return new IntelligenceConversationRequest
            {
                Label = "chat", Instructions = "You answer about the weather.", Messages = messages, MaximumOutputTokens = 500,
                Tools = [new IntelligenceToolDeclaration { Name = "weather", Description = "The weather in a city.", InputSchema = WEATHER }]
            };
        }

        private static IntelligenceMessage Assistant(string text, params IntelligenceToolCallPart[] calls)
        {
            var parts = new List<IntelligencePart>();
            if (text.Length > 0)
                parts.Add(new IntelligenceTextPart(text));
            parts.AddRange(calls);
            return new IntelligenceMessage { Role = IntelligenceRole.Assistant, Parts = parts };
        }

        private static async Task<List<IntelligenceStreamEvent>> Events(IntelligenceProviderOpenAI provider, IntelligenceConversationRequest request)
        {
            var events = new List<IntelligenceStreamEvent>();
            await foreach (var item in provider.StreamAsync(request))
                events.Add(item);

            return events;
        }

        private static string Answer(string content)
        {
            return JsonSerializer.Serialize(new
            {
                model = "observed-model", choices = new[] { new { index = 0, message = new { role = "assistant", content }, finish_reason = "stop" } },
                usage = new { prompt_tokens = 42, completion_tokens = 17 }
            });
        }

        private static string Calls(string finish, params (string Id, string Name, string Arguments)[] calls)
        {
            return JsonSerializer.Serialize(new
            {
                model = "observed-model",
                choices = new[]
                {
                    new
                    {
                        index = 0, finish_reason = finish,
                        message = new { role = "assistant", content = (string?)null, tool_calls = calls.Select(call => new { id = call.Id, type = "function", function = new { name = call.Name, arguments = call.Arguments } }).ToArray() }
                    }
                },
                usage = new { prompt_tokens = 42, completion_tokens = 17, prompt_tokens_details = new { cached_tokens = 8 } }
            });
        }

        private static string Sse(params string[] chunks)
        {
            var text = new StringBuilder();
            foreach (var chunk in chunks)
                text.Append("data: ").Append(chunk).Append("\n\n");

            return text.ToString();
        }

        #endregion
    }
}
