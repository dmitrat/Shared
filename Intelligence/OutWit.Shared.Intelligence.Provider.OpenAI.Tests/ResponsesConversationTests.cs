using System.Net;
using OutWit.Shared.Intelligence.Provider.OpenAI.Tests.Fixtures;
using OutWit.Shared.Intelligence.Providers.Exceptions;
using OutWit.Shared.Intelligence.Providers.Model;
using OutWit.Shared.Intelligence.Providers.Utils;
using static OutWit.Shared.Intelligence.Provider.OpenAI.Tests.Fixtures.ResponsesFixture;

namespace OutWit.Shared.Intelligence.Provider.OpenAI.Tests
{
    /// <summary>
    /// A conversation with OpenAI's own service, over its Responses API: what is sent, what comes back, the model's
    /// reasoning given back where it stood, and what is asked again and what is not.
    /// </summary>
    [TestFixture]
    public sealed class ResponsesConversationTests
    {
        #region Request Tests

        [Test]
        public async Task TheInstructionsAreTheFirstMessageTest()
        {
            var server = Server(Answer(Message("Fine.")));
            var request = Turn();
            request.Seed = 7;
            request.MaximumOutputTokens = 5;

            await Client(server).ConverseAsync(request);

            var sent = Sent(server);
            Assert.Multiple(() =>
            {
                Assert.That(server.Url!.AbsoluteUri, Is.EqualTo("https://api.openai.com/v1/responses"));
                Assert.That(sent.GetProperty("input")[0].GetRawText(), Is.EqualTo("""{"role":"developer","content":"You answer about the weather."}"""));
                Assert.That(sent.GetProperty("input")[1].GetRawText(), Is.EqualTo("""{"role":"user","content":[{"type":"input_text","text":"Weather?"}]}"""));
                Assert.That(sent.TryGetProperty("instructions", out _), Is.False, "some models keep nothing of that field in the cache");
                Assert.That(sent.TryGetProperty("seed", out _), Is.False);
                Assert.That(sent.TryGetProperty("reasoning", out _), Is.False);
                Assert.That(sent.TryGetProperty("prompt_cache_options", out _), Is.False);
                Assert.That((sent.GetProperty("store").GetBoolean(), sent.GetProperty("stream").GetBoolean()), Is.EqualTo((false, false)));
                Assert.That(sent.GetProperty("max_output_tokens").GetInt32(), Is.EqualTo(16), "the least the service takes");
                Assert.That(sent.GetProperty("tool_choice").GetString(), Is.EqualTo("auto"));
                Assert.That((sent.GetProperty("tools")[0].GetProperty("name").GetString(), sent.GetProperty("tools")[0].GetProperty("strict").GetBoolean()), Is.EqualTo(("weather", false)));
            });
        }

        [Test]
        public async Task ASchemaAChoiceAndACacheNotWantedAreToldTest()
        {
            var server = Server(Answer(Message("{}")));
            var request = Turn();
            request.AnswerSchema = WEATHER;
            request.ToolChoice = IntelligenceToolChoice.Specific("weather");
            request.Reasoning = IntelligenceReasoning.High;

            await Client(server, isCached: false).ConverseAsync(request);

            var sent = Sent(server);
            var format = sent.GetProperty("text").GetProperty("format");
            Assert.Multiple(() =>
            {
                Assert.That((format.GetProperty("type").GetString(), format.GetProperty("name").GetString(), format.GetProperty("strict").GetBoolean()), Is.EqualTo(("json_schema", "answer", false)));
                Assert.That(sent.GetProperty("tool_choice").GetRawText(), Is.EqualTo("""{"type":"function","name":"weather"}"""));
                Assert.That(sent.GetProperty("reasoning").GetProperty("effort").GetString(), Is.EqualTo("high"));
                Assert.That(sent.GetProperty("prompt_cache_options").GetProperty("mode").GetString(), Is.EqualTo("explicit"));
            });
        }

        [Test]
        public async Task AnImageGoesInAToolsAnswerTest()
        {
            var server = Server(Answer(Message("A plot.")));
            var request = Turn(IntelligenceMessage.User("Plot?"),
                new IntelligenceMessage { Role = IntelligenceRole.Assistant, Parts = [new IntelligenceToolCallPart("c1", "weather", "{}"), new IntelligenceToolCallPart("c2", "weather", "{}")] },
                IntelligenceMessage.Tools(new IntelligenceToolResultPart("c1", [new IntelligenceTextPart("Here."), new IntelligenceImagePart("image/png", [1, 2, 3])]),
                    new IntelligenceToolResultPart("c2", "no station", isError: true)));

            await Client(server).ConverseAsync(request);

            var input = Sent(server).GetProperty("input");
            Assert.Multiple(() =>
            {
                Assert.That(input[4].GetProperty("output").GetRawText(),
                    Is.EqualTo("""[{"type":"input_text","text":"Here."},{"type":"input_image","image_url":"data:image/png;base64,AQID","detail":"auto"}]"""));
                Assert.That(input[5].GetProperty("output").GetString(), Is.EqualTo("[error] no station"));
                Assert.That(Client(server).Capabilities.Supports(IntelligenceCapability.ImageToolResults), Is.True);
                Assert.That(Client(server).Capabilities.Supports(IntelligenceCapability.StructuredOutputWithTools), Is.True);
            });
        }

        [Test]
        public async Task ACompatibleServerIsStillAskedForChatCompletionsTest()
        {
            var server = new ChatServerFixture();

            await Client(server, LOCAL).ConverseAsync(Turn());

            Assert.That(server.Url!.AbsoluteUri, Is.EqualTo("http://lab-machine.local:8000/v1/chat/completions"));
            Assert.That((Sent(server).TryGetProperty("messages", out _), Sent(server).TryGetProperty("max_tokens", out _)), Is.EqualTo((true, true)));
        }

        [Test]
        public void ASummaryIsNotAskedForTest()
        {
            var server = new ChatServerFixture();
            var request = Turn();
            request.IsCompaction = true;

            var error = Assert.ThrowsAsync<IntelligenceCapabilityException>(async () => await Client(server).ConverseAsync(request));

            Assert.That((error!.Capability, server.Calls), Is.EqualTo((IntelligenceCapability.Compaction, 0)));
        }

        #endregion

        #region Answer Tests

        [Test]
        public async Task TwoCallsOfOneAnswerAreAnsweredByTheirIdsTest()
        {
            var server = Server(Answer(Reasoning("aaa"), Message("Let me look.", "commentary"), Call("call_a", """{"city":"Haifa"}"""), Call("call_b", """{"city":"Acre"}""")), Answer(Message("Both warm.")));
            var provider = Client(server);
            var asked = IntelligenceMessage.User("Weather in both?");

            var response = await provider.ConverseAsync(Turn(asked));
            await provider.ConverseAsync(Turn(asked, response.Message, IntelligenceMessage.Tools(new IntelligenceToolResultPart("call_a", "21"), new IntelligenceToolResultPart("call_b", "19"))));

            var input = Sent(server, 1).GetProperty("input");
            Assert.Multiple(() =>
            {
                Assert.That((response.Stop, response.ModelId, response.IsContinuationDropped), Is.EqualTo((IntelligenceConversationStopKind.ToolCalls, "observed-model", false)));
                Assert.That(response.Message.ToolCalls.Select(call => (call.CallId, call.Arguments)), Is.EqualTo(new[] { ("call_a", """{"city":"Haifa"}"""), ("call_b", """{"city":"Acre"}""") }));
                Assert.That(Kinds(Sent(server, 1)), Is.EqualTo(new[] { "developer", "user", "reasoning", "message", "function_call", "function_call", "function_call_output", "function_call_output" }));
                Assert.That(input[2].GetRawText(), Is.EqualTo(Reasoning("aaa")), "whole, as it came");
                Assert.That((input[4].GetProperty("call_id").GetString(), input[7].GetProperty("call_id").GetString()), Is.EqualTo(("call_a", "call_b")));
            });
        }

        [Test]
        public async Task TheTokensAreCountedWithThoseOfTheCacheTest()
        {
            var usage = (await Client(Server(Answer(Message("Fine.")))).ConverseAsync(Turn())).Usage;

            Assert.That((usage.InputTokens, usage.CachedInputTokens, usage.CacheWriteInputTokens, usage.OutputTokens, usage.ReasoningTokens), Is.EqualTo(((int?)285, (int?)200, (int?)60, (int?)40, (int?)25)));
        }

        [TestCase("incomplete", "max_output_tokens", IntelligenceConversationStopKind.OutputLimit)]
        [TestCase("incomplete", "content_filter", IntelligenceConversationStopKind.Refused)]
        [TestCase("incomplete", "something_new", IntelligenceConversationStopKind.Incomplete)]
        [TestCase("completed", null, IntelligenceConversationStopKind.Complete)]
        public async Task WhyTheModelStoppedIsToldTest(string status, string? reason, IntelligenceConversationStopKind stop)
        {
            var ended = Ended(status, reason, Reasoning("aaa"), Message("Fine."));

            var whole = await Client(Server(ended)).ConverseAsync(Turn());
            var streamed = await Events(Client(Server(Sse([.. Pieces(Reasoning("aaa"), Message("Fine.")), End(ended)]))), Turn());

            Assert.That((whole.Stop, streamed[^1].Response!.Stop), Is.EqualTo((stop, stop)));
            Assert.That(whole.Message.Continuation is null, Is.EqualTo(stop == IntelligenceConversationStopKind.Incomplete), "what broke off keeps no reasoning");
            Assert.That(streamed[^1].Response!.Message.Continuation, Is.EqualTo(whole.Message.Continuation));
        }

        [Test]
        public async Task ARefusalIsToldInAWholeAnswerAndInAStreamTest()
        {
            var refusal = Message("I can't help with that.", type: "refusal");

            var whole = await Client(Server(Answer(refusal))).ConverseAsync(Turn());
            var streamed = await Events(Client(Server(Stream(refusal))), Turn());

            Assert.That((whole.Stop, streamed[^1].Response!.Stop), Is.EqualTo((IntelligenceConversationStopKind.Refused, IntelligenceConversationStopKind.Refused)));
            Assert.That(whole.Message.Text + streamed[^1].Response!.Message.Text, Is.Empty);
        }

        [Test]
        public async Task ACallCutOffIsNeverHandedOnTest()
        {
            string[] items = [Call("call_a", """{"city":"Acre"}"""), Call("call_b", string.Empty, "incomplete")];
            var ended = Ended("incomplete", "max_output_tokens", items);

            var whole = await Client(Server(ended)).ConverseAsync(Turn());
            var streamed = await Events(Client(Server(Sse([.. Pieces(items), End(ended)]))), Turn());
            var unended = await Events(Client(Server(Sse([.. Pieces(items).SkipLast(1), End(ended)]))), Turn());

            foreach (var response in new[] { whole, streamed[^1].Response!, unended[^1].Response! })
            {
                Assert.That(response.Message.ToolCalls.Select(call => call.CallId), Is.EqualTo(new[] { "call_a" }), "without its first argument it is not a call without arguments");
                Assert.That(response.Stop, Is.EqualTo(IntelligenceConversationStopKind.Incomplete));
            }
        }

        [Test]
        public void AnAnswerThatIsNoResponseIsUnreadableTest()
        {
            Assert.ThrowsAsync<IntelligenceEnvelopeException>(async () => await Client(Server("{}")).ConverseAsync(Turn()));
            Assert.ThrowsAsync<IntelligenceEnvelopeException>(async () => await Client(Server("<html>")).ConverseAsync(Turn()));
        }

        #endregion

        #region Reasoning Tests

        [Test]
        public async Task TheReasoningGoesBackBeforeWhatItLedToAlsoFromAKeptHistoryTest()
        {
            string[] items = [Reasoning("aaa"), Message("Let me look.", "commentary"), Reasoning("bbb"), Call("call_a", "{}")];
            var first = Server(Stream(items));
            var second = Server(Answer(Reasoning("ccc"), Message("Warm.", "final_answer")), Answer(Message("Yes.")));

            var called = (await Events(Client(first), Turn()))[^1].Response!.Message;
            var history = IntelligenceMessageJson.Read(IntelligenceMessageJson.Write([IntelligenceMessage.User("Weather?"), called, IntelligenceMessage.Tools(new IntelligenceToolResultPart("call_a", "21"))]));
            var answered = await Client(second).ConverseAsync(Turn([.. history]));
            await Client(second).ConverseAsync(Turn([.. history, answered.Message, IntelligenceMessage.User("Sure?")]));

            var sent = Sent(second, 1);
            Assert.Multiple(() =>
            {
                Assert.That(called.ContinuationProvider, Is.EqualTo("openai"));
                Assert.That(Kinds(sent), Is.EqualTo(new[] { "developer", "user", "reasoning", "message", "reasoning", "function_call", "function_call_output", "reasoning", "message", "user" }));
                Assert.That(sent.GetProperty("input")[4].GetRawText(), Is.EqualTo(Reasoning("bbb")));
                Assert.That((sent.GetProperty("input")[3].GetProperty("phase").GetString(), sent.GetProperty("input")[8].GetProperty("phase").GetString()), Is.EqualTo(("commentary", "final_answer")));
            });
        }

        [Test]
        public async Task AConversationBegunWithAnotherServiceGoesOnWithoutItsReasoningTest()
        {
            var server = Server(Answer(Message("Yes.")));
            var claude = new IntelligenceMessage
            {
                Role = IntelligenceRole.Assistant, Parts = [new IntelligenceToolCallPart("toolu_01", "weather", "{}")], Continuation = """[{"at":0,"block":{"type":"thinking","signature":"sig-1"}}]""", ContinuationProvider = "anthropic"
            };

            var response = await Client(server).ConverseAsync(Turn(IntelligenceMessage.User("Weather?"), claude, IntelligenceMessage.Tools(new IntelligenceToolResultPart("toolu_01", "21"))));

            Assert.That(server.RequestJson, Does.Not.Contain("sig-1"));
            Assert.That(Kinds(Sent(server)), Is.EqualTo(new[] { "developer", "user", "function_call", "function_call_output" }));
            Assert.That(response.IsContinuationDropped, Is.False);
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task ReasoningNotTakenBackIsLeftOutOnceTest(bool isStreamed)
        {
            var server = Server(Error("invalid_encrypted_content"), isStreamed ? Stream(Message("Yes.")) : Answer(Message("Yes.")));
            var request = Turn(IntelligenceMessage.User("Weather?"), Thought("Warm."), IntelligenceMessage.User("Sure?"));

            var response = isStreamed ? (await Events(Client(server), request))[^1].Response! : await Client(server).ConverseAsync(request);

            Assert.Multiple(() =>
            {
                Assert.That((server.Calls, response.IsContinuationDropped, response.Message.Text), Is.EqualTo((2, true, "Yes.")));
                Assert.That(Kinds(Sent(server, 1)), Is.EqualTo(new[] { "developer", "user", "message", "user" }));
                Assert.That(Sent(server, 1).GetProperty("input")[2].GetProperty("phase").GetString(), Is.EqualTo("final_answer"), "only the reasoning is left out");
            });
        }

        [Test]
        public void ReasoningRefusedTwiceIsTheRefusalTest()
        {
            var again = Server(Error("invalid_encrypted_content"));
            var bare = Server(Error("invalid_encrypted_content"));

            Assert.ThrowsAsync<IntelligenceTransportException>(async () => await Client(again).ConverseAsync(Turn(IntelligenceMessage.User("Weather?"), Thought("Warm."), IntelligenceMessage.User("Sure?"))));
            Assert.ThrowsAsync<IntelligenceTransportException>(async () => await Client(bare).ConverseAsync(Turn()));

            Assert.That((again.Calls, bare.Calls), Is.EqualTo((2, 1)), "and with no reasoning sent there is nothing to leave out");
        }

        #endregion

        #region Refusal Tests

        [Test]
        public async Task TheLeastEffortAModelTakesIsRememberedTest()
        {
            var refused = Error("unsupported_value", "reasoning.effort");
            var server = Server(refused, refused, Answer(Message("Fine.")));
            var provider = Client(server);
            var request = Turn();
            request.Reasoning = IntelligenceReasoning.None;

            await provider.ConverseAsync(request);
            await provider.ConverseAsync(request);

            Assert.That(Enumerable.Range(0, server.Calls).Select(index => Sent(server, index).GetProperty("reasoning").GetProperty("effort").GetString()), Is.EqualTo(new[] { "none", "minimal", "low", "low" }));
        }

        [Test]
        public async Task AModelThatDoesNotThinkIsAskedWithNoEffortTest()
        {
            var server = Server(Error("unsupported_parameter", "reasoning.effort"), Answer(Message("Fine.")));
            var request = Turn();
            request.Reasoning = IntelligenceReasoning.None;

            await Client(server).ConverseAsync(request);

            Assert.That((server.Calls, Sent(server, 1).TryGetProperty("reasoning", out _)), Is.EqualTo((2, false)));
        }

        [TestCase("unsupported_value", "temperature")]
        [TestCase("invalid_json_schema", "text.format.schema")]
        [TestCase("unknown_parameter", null)]
        public void AnyOtherRefusalIsNotAskedAgainAndSaysItsCodeTest(string code, string? parameter)
        {
            var logger = new LoggerFixture();
            var server = Server(Error(code, parameter));
            var request = Turn();
            request.Reasoning = IntelligenceReasoning.None;

            var error = Assert.ThrowsAsync<IntelligenceTransportException>(async () => await Client(server, logger: logger).ConverseAsync(request));

            Assert.Multiple(() =>
            {
                Assert.That(server.Calls, Is.EqualTo(1));
                Assert.That((error!.Code, error.StatusCode, error.ServiceCode, error.ServiceParameter), Is.EqualTo((IntelligenceTransportErrorCode.Rejected, (int?)400, code, parameter)));
                Assert.That(logger.Entries, Has.Some.Contains(code));
                Assert.That(string.Join('\n', logger.Entries) + error, Does.Not.Contain("secret words"), "the message can hold what was asked");
            });
        }

        [Test]
        public void ACodeThatIsNoWordOfAProtocolIsPassedOverTest()
        {
            var error = Assert.ThrowsAsync<IntelligenceTransportException>(async () => await Client(Server(Error("the city of the person", "input: Haifa"))).ConverseAsync(Turn()));

            Assert.That((error!.ServiceCode, error.ServiceParameter), Is.EqualTo(((string?)null, (string?)null)));
        }

        [Test]
        public void ALimitSaysItsCodeTooTest()
        {
            var error = Assert.ThrowsAsync<IntelligenceTransportException>(async () =>
                await Client(new ChatServerFixture().Then(HttpStatusCode.TooManyRequests, Error("insufficient_quota"))).ConverseAsync(Turn()));

            Assert.That((error!.Code, error.ServiceCode), Is.EqualTo((IntelligenceTransportErrorCode.Throttled, "insufficient_quota")));
        }

        #endregion

        #region Tools

        private static IntelligenceMessage Thought(string text)
        {
            return new IntelligenceMessage
            {
                Role = IntelligenceRole.Assistant, Parts = [new IntelligenceTextPart(text)], ContinuationProvider = "openai",
                Continuation = $$"""[{"at":0,"item":{{Reasoning("old")}}},{"at":0,"phase":"final_answer"}]"""
            };
        }

        #endregion
    }
}
