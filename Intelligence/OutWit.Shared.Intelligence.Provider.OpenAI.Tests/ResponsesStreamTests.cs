using System.Text.Json.Nodes;
using OutWit.Shared.Intelligence.Provider.OpenAI.Tests.Fixtures;
using OutWit.Shared.Intelligence.Providers.Exceptions;
using OutWit.Shared.Intelligence.Providers.Model;
using static OutWit.Shared.Intelligence.Provider.OpenAI.Tests.Fixtures.ResponsesFixture;

namespace OutWit.Shared.Intelligence.Provider.OpenAI.Tests
{
    /// <summary>
    /// The Responses API's stream: told event by event and ended by one completion or one failure; a refusal the service
    /// says inside an accepted request, before the answer, is the refusal its status would have been.
    /// </summary>
    [TestFixture]
    public sealed class ResponsesStreamTests
    {
        #region Constants

        private const string CREATED = """{"type":"response.created","response":{"status":"in_progress"}}""";

        private const string TOO_LONG = """{"type":"error","error":{"type":"invalid_request_error","code":"context_length_exceeded","message":"secret words","param":"input"}}""";

        #endregion

        #region Stream Tests

        [Test]
        public async Task AStreamIsToldEventByEventAndEndsWithItsResponseTest()
        {
            var server = Server(Stream(Reasoning("aaa"), Message("Let me look.", "commentary"), Call("call_a", """{"city":"Haifa"}"""), Call("call_b", """{"city":"Acre"}""")));

            var events = await Events(Client(server), Turn());

            var response = events[^1].Response!;
            Assert.Multiple(() =>
            {
                Assert.That(Sent(server).GetProperty("stream").GetBoolean(), Is.True);
                Assert.That(events.Select(item => item.Kind), Is.EqualTo(new[]
                {
                    IntelligenceStreamEventKind.Started, IntelligenceStreamEventKind.TextDelta, IntelligenceStreamEventKind.TextDelta,
                    IntelligenceStreamEventKind.ToolCallStarted, IntelligenceStreamEventKind.ToolArgumentsDelta, IntelligenceStreamEventKind.ToolArgumentsDelta, IntelligenceStreamEventKind.ToolCallCompleted,
                    IntelligenceStreamEventKind.ToolCallStarted, IntelligenceStreamEventKind.ToolArgumentsDelta, IntelligenceStreamEventKind.ToolArgumentsDelta, IntelligenceStreamEventKind.ToolCallCompleted,
                    IntelligenceStreamEventKind.UsageUpdated, IntelligenceStreamEventKind.Completed
                }));
                Assert.That(events.Select(item => item.Sequence), Is.EqualTo(Enumerable.Range(0, events.Count).Select(index => (long)index)));
                Assert.That((response.Stop, response.ModelId, response.Message.Text), Is.EqualTo((IntelligenceConversationStopKind.ToolCalls, "observed-model", "Let me look.")));
                Assert.That(response.Message.ToolCalls.Select(call => (call.CallId, call.Arguments)), Is.EqualTo(new[] { ("call_a", """{"city":"Haifa"}"""), ("call_b", """{"city":"Acre"}""") }));
                Assert.That((response.Usage.CachedInputTokens, response.Usage.CacheWriteInputTokens), Is.EqualTo(((int?)200, (int?)60)));
            });
        }

        [Test]
        public async Task AStreamAndAWholeAnswerMakeOneResponseTest()
        {
            string[] items = [Reasoning("aaa"), Message("One.", "commentary"), Message("Two.", "commentary"), Reasoning("bbb"), Call("call_a", "{}"), Reasoning("ccc")];

            var streamed = (await Events(Client(Server(Stream(items))), Turn()))[^1].Response!;
            var whole = await Client(Server(Answer(items))).ConverseAsync(Turn());

            whole.Message.Id = streamed.Message.Id;
            Assert.That(streamed.Is(whole), Is.True);
            Assert.That(whole.Message.Parts, Has.Count.EqualTo(3), "two texts stay two parts");
            Assert.That(whole.Message.Continuation, Does.Contain("bbb").And.Not.Contain("ccc"), "reasoning that nothing followed is of no use");
        }

        [Test]
        public async Task AnItemThatComesOnlyWholeIsTakenTest()
        {
            string[] items = [Message("Fine."), Call("call_a", """{"city":"Haifa"}""")];
            var server = Server(Sse(CREATED, Event("response.output_item.done", 0, ("item", JsonNode.Parse(items[0])!)),
                """{"type":"response.something.new","output_index":1}""", """{"type":"keepalive"}""",
                Event("response.output_item.done", 1, ("item", JsonNode.Parse(items[1])!)), End(Answer(items))));

            var response = (await Events(Client(server), Turn()))[^1].Response!;

            Assert.That((response.Message.Text, response.Message.ToolCalls.Single().Arguments), Is.EqualTo(("Fine.", """{"city":"Haifa"}""")));
        }

        #endregion

        #region Failure Tests

        [Test]
        public async Task AStreamCutOffIsAFailureAndItsCallNeverCompletesTest()
        {
            var events = await Events(Client(Server(Sse([.. Pieces(Call("call_a", """{"city":"Haifa"}""")).SkipLast(1)]))), Turn());

            Assert.That((events[^1].Kind, events[^1].Error), Is.EqualTo((IntelligenceStreamEventKind.Failed, (IntelligenceTransportErrorCode?)IntelligenceTransportErrorCode.Network)));
            Assert.That(events.Any(item => item.Kind == IntelligenceStreamEventKind.ToolCallCompleted), Is.False);
        }

        [Test]
        public void AStreamThatEndsBeforeItsAnswerIsADroppedConnectionTest()
        {
            var error = Assert.ThrowsAsync<IntelligenceTransportException>(async () => await Events(Client(Server(Sse(CREATED))), Turn()));

            Assert.That((error!.Code, error.Label), Is.EqualTo((IntelligenceTransportErrorCode.Network, "chat")));
        }

        [Test]
        public void AConversationTooLongForTheModelIsRefusedAsByStatusTest()
        {
            var server = Server(Sse(CREATED, """{"type":"response.in_progress","response":{}}""", TOO_LONG,
                """{"type":"response.failed","response":{"status":"failed","error":{"code":"context_length_exceeded"}}}"""));

            var error = Assert.ThrowsAsync<IntelligenceTransportException>(async () => await Events(Client(server), Turn()));

            Assert.That((error!.Code, error.StatusCode, error.IsContextFull, error.ServiceCode, error.ServiceParameter), Is.EqualTo((IntelligenceTransportErrorCode.Rejected, (int?)400, true, "context_length_exceeded", "input")));
        }

        [TestCase("""{"type":"error","error":{"type":"invalid_request_error","code":"validation_error"}}""", IntelligenceTransportErrorCode.Rejected, "validation_error")]
        [TestCase("""{"type":"error","code":"rate_limit_exceeded","param":null}""", IntelligenceTransportErrorCode.Throttled, "rate_limit_exceeded")]
        [TestCase("""{"type":"response.failed","response":{"error":{"code":"server_error"}}}""", IntelligenceTransportErrorCode.Unavailable, "server_error")]
        [TestCase("""{"type":"response.failed","response":{"error":null}}""", IntelligenceTransportErrorCode.Rejected, null)]
        public async Task AFailureIsThrownBeforeTheAnswerAndToldAfterItBeganTest(string failure, IntelligenceTransportErrorCode code, string? serviceCode)
        {
            var logger = new LoggerFixture();

            var error = Assert.ThrowsAsync<IntelligenceTransportException>(async () => await Events(Client(Server(Sse(failure))), Turn()));
            var events = await Events(Client(Server(Sse([.. Pieces(Message("Fine.")), failure])), logger: logger), Turn());

            Assert.That((error!.Code, error.ServiceCode), Is.EqualTo((code, serviceCode)));
            Assert.That((events[^1].Kind, events[^1].Error), Is.EqualTo((IntelligenceStreamEventKind.Failed, (IntelligenceTransportErrorCode?)code)));
            Assert.That(logger.Entries, Has.Some.Contains($"code {serviceCode}"));
        }

        [Test]
        public async Task AnEffortRefusedInTheStreamIsAskedAgainTest()
        {
            var refused = Sse("""{"type":"error","error":{"code":"unsupported_value","param":"reasoning.effort"}}""");
            var server = Server(refused, refused, Stream(Message("Fine.")));
            var request = Turn();
            request.Reasoning = IntelligenceReasoning.None;

            var events = await Events(Client(server), request);

            Assert.That((server.Calls, events[^1].Response!.Message.Text), Is.EqualTo((3, "Fine.")));
            Assert.That(events.Count(item => item.Kind == IntelligenceStreamEventKind.Started), Is.EqualTo(1));
        }

        [Test]
        public async Task AStreamThatCannotBeReadIsAFailureWithoutACategoryTest()
        {
            var begun = Sse([.. Pieces(Message("Fine."))]);

            Assert.ThrowsAsync<IntelligenceEnvelopeException>(async () => await Events(Client(Server("data: { not json\n\n")), Turn()));
            var events = await Events(Client(Server(begun + "data: { not json\n\n")), Turn());

            Assert.That((events[^1].Kind, events[^1].Error), Is.EqualTo((IntelligenceStreamEventKind.Failed, (IntelligenceTransportErrorCode?)null)));
        }

        #endregion
    }
}
