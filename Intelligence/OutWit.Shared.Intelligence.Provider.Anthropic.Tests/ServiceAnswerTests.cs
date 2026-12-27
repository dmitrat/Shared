using System.Net;
using OutWit.Shared.Intelligence.Provider.Anthropic.Tests.Fixtures;
using OutWit.Shared.Intelligence.Providers.Exceptions;
using OutWit.Shared.Intelligence.Providers.Model;

namespace OutWit.Shared.Intelligence.Provider.Anthropic.Tests
{
    /// <summary>
    /// What Claude's service says besides an answer: how long to wait, that a conversation does not fit, which models it
    /// has and what each can do; and why it did not list them.
    /// </summary>
    [TestFixture]
    public sealed class ServiceAnswerTests
    {
        #region Constants

        private const string TOO_LONG = """{"type":"error","error":{"type":"invalid_request_error","message":"prompt is too long: 1000201 tokens > 1000000 maximum"}}""";

        private const string LIMIT = """{"type":"error","error":{"type":"rate_limit_error","message":"slow down"}}""";

        private const string FULL = """{"model":"claude-opus-5-6","stop_reason":"model_context_window_exceeded","content":[{"type":"text","text":"It is"}],"usage":{"input_tokens":42,"output_tokens":17}}""";

        private const string FIRST_PAGE = """
            {"data":[
            {"type":"model","id":"claude-opus-5-6","display_name":"Claude Opus 5.6","created_at":"2026-11-01T00:00:00Z","max_input_tokens":1000000,"max_tokens":128000,
             "capabilities":{"image_input":{"supported":true},"structured_outputs":{"supported":false}}},
            {"type":"model","id":"claude-haiku-5-5","display_name":"","created_at":"2026-10-01T00:00:00Z","max_input_tokens":null,"max_tokens":null,"capabilities":null}],
            "has_more":true,"first_id":"claude-opus-5-6","last_id":"claude-haiku-5-5"}
            """;

        private const string LAST_PAGE = """
            {"data":[{"type":"model","id":"claude-text-only","display_name":"Text only","created_at":"2026-10-01T00:00:00Z","capabilities":{"image_input":{"supported":false}}}],
            "has_more":false,"first_id":"claude-text-only","last_id":"claude-text-only"}
            """;

        #endregion

        #region Failure Tests

        [Test]
        public void ALimitSaysHowLongToWaitTest()
        {
            var handler = new HttpMessageHandlerFixture { RetryAfter = TimeSpan.FromMinutes(12) };
            handler.Answers.Enqueue((HttpStatusCode.TooManyRequests, LIMIT));

            var error = Assert.ThrowsAsync<IntelligenceTransportException>(async () => await Provider(handler).ConverseAsync(Turn()));

            Assert.That((error!.Code, error.RetryAfter, error.IsContextFull), Is.EqualTo((IntelligenceTransportErrorCode.Throttled, (TimeSpan?)TimeSpan.FromMinutes(12), false)));
        }

        [TestCase(HttpStatusCode.BadRequest, TOO_LONG, true)]
        [TestCase(HttpStatusCode.RequestEntityTooLarge, LIMIT, true)]
        [TestCase(HttpStatusCode.BadRequest, LIMIT, false)]
        public void AConversationThatDoesNotFitIsToldApartTest(HttpStatusCode status, string body, bool isFull)
        {
            var handler = new HttpMessageHandlerFixture();
            handler.Answers.Enqueue((status, body));
            handler.Answers.Enqueue((status, body));

            var whole = Assert.ThrowsAsync<IntelligenceTransportException>(async () => await Provider(handler).ConverseAsync(Turn()));
            var streamed = Assert.ThrowsAsync<IntelligenceTransportException>(async () =>
            {
                await foreach (var _ in Provider(handler).StreamAsync(Turn()))
                {
                }
            });

            Assert.That((whole!.IsContextFull, whole.RetryAfter, whole.Message), Is.EqualTo((isFull, (TimeSpan?)null, "The model service did not complete the request.")), "the service's words stay here");
            Assert.That(streamed!.IsContextFull, Is.EqualTo(isFull));
        }

        [TestCase("""{"type":"error","error":{"type":"not_found_error","message":"model: claude-none"}}""", true)]
        [TestCase("<html>nothing here</html>", false)]
        public void AModelTheServiceDoesNotHaveIsToldApartTest(string body, bool isMissing)
        {
            var handler = new HttpMessageHandlerFixture();
            handler.Answers.Enqueue((HttpStatusCode.NotFound, body));

            var error = Assert.ThrowsAsync<IntelligenceTransportException>(async () => await Provider(handler).ConverseAsync(Turn()));

            Assert.That((error!.StatusCode, error.IsModelMissing), Is.EqualTo(((int?)404, isMissing)));
        }

        [Test]
        public async Task AnAnswerThatFilledTheContextSaysSoTest()
        {
            var response = await Provider(new HttpMessageHandlerFixture { RawResponse = FULL }).ConverseAsync(Turn());

            Assert.That((response.Stop, response.Message.Text), Is.EqualTo((IntelligenceConversationStopKind.ContextFull, "It is")));
        }

        #endregion

        #region Model Tests

        [Test]
        public async Task TheModelsAreListedPageByPageTest()
        {
            var handler = new HttpMessageHandlerFixture();
            handler.Answers.Enqueue((HttpStatusCode.OK, FIRST_PAGE));
            handler.Answers.Enqueue((HttpStatusCode.OK, LAST_PAGE));

            var list = await Provider(handler, model: string.Empty).ListAsync();

            var (opus, haiku, text) = (list.Models[0], list.Models[1], list.Models[2]);
            Assert.Multiple(() =>
            {
                Assert.That(list.IsListed, Is.True, "no model is chosen yet, and none is needed");
                Assert.That(handler.Urls[0], Does.StartWith("/v1/models?").And.Contain("limit=1000"));
                Assert.That(handler.Urls[1], Does.Contain("after_id=claude-haiku-5-5"));
                Assert.That((opus.DisplayName, opus.ContextTokens, opus.MaximumOutputTokens), Is.EqualTo(("Claude Opus 5.6", (int?)1000000, (int?)128000)));
                Assert.That(opus.Capabilities.StateOf(IntelligenceCapability.StructuredOutput), Is.EqualTo(IntelligenceCapabilityState.Unsupported), "as the service says of it");
                Assert.That(opus.Capabilities.SourceOf(IntelligenceCapability.VisionInput), Is.EqualTo(IntelligenceCapabilitySource.EndpointReported));
                Assert.That(opus.Capabilities.StateOf(IntelligenceCapability.ToolChoice), Is.EqualTo(IntelligenceCapabilityState.Unsupported));
                Assert.That((haiku.DisplayName, haiku.ContextTokens), Is.EqualTo(("claude-haiku-5-5", (int?)null)));
                Assert.That(haiku.Capabilities.StateOf(IntelligenceCapability.ToolChoice), Is.EqualTo(IntelligenceCapabilityState.Supported));
                Assert.That(text.Capabilities.StateOf(IntelligenceCapability.VisionInput), Is.EqualTo(IntelligenceCapabilityState.Unsupported));
                Assert.That(text.Capabilities.StateOf(IntelligenceCapability.ImageToolResults), Is.EqualTo(IntelligenceCapabilityState.Unsupported));
            });
        }

        [Test]
        public async Task OneModelIsFoundOrNotTest()
        {
            var handler = new HttpMessageHandlerFixture();
            handler.Answers.Enqueue((HttpStatusCode.OK, """{"type":"model","id":"claude-opus-5-6","display_name":"Claude Opus 5.6","created_at":"2026-11-01T00:00:00Z","max_input_tokens":1000000}"""));
            handler.Answers.Enqueue((HttpStatusCode.NotFound, """{"type":"error","error":{"type":"not_found_error","message":"model: x"}}"""));

            var found = await Provider(handler).FindAsync("claude-opus-5-6");
            var missing = await Provider(handler).FindAsync("claude-none");

            Assert.That((found!.Id, found.ContextTokens), Is.EqualTo(("claude-opus-5-6", (int?)1000000)));
            Assert.That(handler.Urls[0], Does.StartWith("/v1/models/claude-opus-5-6"));
            Assert.That(missing, Is.Null);
            Assert.That(await Provider(handler).FindAsync("two words"), Is.Null);
            Assert.That(handler.Calls, Is.EqualTo(2), "a name that is none is not asked for");

            handler.Answers.Enqueue((HttpStatusCode.OK, """{"type":"model","id":"claude-haiku-5-5","display_name":"Claude Haiku 5.5","created_at":"2026-11-01T00:00:00Z"}"""));
            Assert.That((await Provider(handler, model: "claude-haiku-5-5").FindAsync(null))!.Id, Is.EqualTo("claude-haiku-5-5"));
            Assert.That(handler.Urls[2], Does.StartWith("/v1/models/claude-haiku-5-5"), "with no name it is the connection's");
        }

        [TestCase(HttpStatusCode.Unauthorized, IntelligenceTransportErrorCode.AccessDenied)]
        [TestCase(HttpStatusCode.ServiceUnavailable, IntelligenceTransportErrorCode.Unavailable)]
        public async Task AServiceThatDoesNotListSaysWhyTest(HttpStatusCode status, IntelligenceTransportErrorCode expected)
        {
            var handler = new HttpMessageHandlerFixture();
            handler.Answers.Enqueue((status, LIMIT));

            var list = await Provider(handler).ListAsync();

            Assert.That((list.IsListed, list.Error, list.StatusCode), Is.EqualTo((false, (IntelligenceTransportErrorCode?)expected, (int?)status)));
        }

        [Test]
        public async Task WhatIsNoListOfModelsIsUnreadableTest()
        {
            var page = new HttpMessageHandlerFixture { RawResponse = "<html>welcome</html>" };
            var other = new HttpMessageHandlerFixture { RawResponse = """{"hello":"there"}""" };

            Assert.That((await Provider(page).ListAsync()).IsUnreadable, Is.True);
            Assert.That((await Provider(other).ListAsync()).IsUnreadable, Is.True);
        }

        [Test]
        public async Task NoKeyIsAResultAndACancellationIsNotTest()
        {
            var handler = new HttpMessageHandlerFixture { Hang = true };
            var keyless = new IntelligenceProviderAnthropic(new IntelligenceConnection { ModelId = "m" }, new KeySourceFixture(null), new HttpClient(handler));
            using var cancelled = new CancellationTokenSource(50);

            Assert.That((await keyless.ListAsync()).Error, Is.EqualTo(IntelligenceTransportErrorCode.NotConfigured));
            Assert.That(async () => await Provider(handler).ListAsync(cancelled.Token), Throws.InstanceOf<OperationCanceledException>());
            Assert.That(Provider(handler).Descriptor.IsHosted, Is.True);
        }

        #endregion

        #region Tools

        private static IntelligenceProviderAnthropic Provider(HttpMessageHandlerFixture handler, string model = "claude-opus-5-6")
        {
            return new IntelligenceProviderAnthropic(new IntelligenceConnection { ModelId = model, MaximumRetries = 0 }, new KeySourceFixture("test-key-not-real"), new HttpClient(handler));
        }

        private static IntelligenceConversationRequest Turn()
        {
            return new IntelligenceConversationRequest { Label = "chat", Instructions = "You answer.", MaximumOutputTokens = 1000, Messages = [IntelligenceMessage.User("Weather?")] };
        }

        #endregion
    }
}
