using System.Net;
using System.Text.Json;
using OutWit.Shared.Intelligence.Provider.OpenAI.Tests.Fixtures;
using OutWit.Shared.Intelligence.Providers;
using OutWit.Shared.Intelligence.Providers.Exceptions;
using OutWit.Shared.Intelligence.Providers.Model;

namespace OutWit.Shared.Intelligence.Provider.OpenAI.Tests
{
    /// <summary>
    /// What an OpenAI-compatible service says besides an answer: how long to wait, that a conversation does not fit, which
    /// models it has; and whether what is sent to it leaves the network.
    /// </summary>
    [TestFixture]
    public sealed class ServiceAnswerTests
    {
        #region Constants

        private const string LOCAL = "http://lab-machine.local:11434/v1/";

        private const string OPENAI = "https://api.openai.com/v1";

        #endregion

        #region Failure Tests

        [Test]
        public void ALimitSaysHowLongToWaitTest()
        {
            var server = new ChatServerFixture().Then(HttpStatusCode.TooManyRequests, "{}", retryAfterSeconds: 3600);

            var error = Assert.ThrowsAsync<IntelligenceTransportException>(async () => await Provider(server, OPENAI).ConverseAsync(Turn()));

            Assert.That((error!.Code, error.RetryAfter), Is.EqualTo((IntelligenceTransportErrorCode.Throttled, (TimeSpan?)TimeSpan.FromHours(1))), "as the service said it, however long the retries waited");
        }

        [TestCase(HttpStatusCode.BadRequest, """{"error":{"message":"This model's maximum context length is 8192 tokens.","code":"context_length_exceeded"}}""", true)]
        [TestCase(HttpStatusCode.BadRequest, """{"error":{"code":400,"message":"the request exceeds the available context size","type":"exceed_context_size_error"}}""", true)]
        [TestCase(HttpStatusCode.RequestEntityTooLarge, "", true)]
        [TestCase(HttpStatusCode.BadRequest, """{"error":{"message":"unknown parameter"}}""", false)]
        public void AConversationThatDoesNotFitIsToldApartTest(HttpStatusCode status, string body, bool isFull)
        {
            var server = new ChatServerFixture().Then(status, body);

            var error = Assert.ThrowsAsync<IntelligenceTransportException>(async () => await Provider(server, LOCAL).ConverseAsync(Turn()));

            Assert.That((error!.Code, error.IsContextFull, error.Message), Is.EqualTo((IntelligenceTransportErrorCode.Rejected, isFull, "The model service did not complete the request.")));
        }

        [TestCase(HttpStatusCode.NotFound, """{"error":{"message":"The model `gpt-9` does not exist or you do not have access to it.","type":"invalid_request_error","code":"model_not_found"}}""", true)]
        [TestCase(HttpStatusCode.NotFound, """{"error":{"message":"model 'gemma4:31b' not found","type":"not_found_error"}}""", true)]
        [TestCase(HttpStatusCode.NotFound, "404 page not found", false)]
        [TestCase(HttpStatusCode.BadRequest, """{"error":{"message":"unknown parameter"}}""", false)]
        public void AModelTheServiceDoesNotHaveIsToldApartTest(HttpStatusCode status, string body, bool isMissing)
        {
            var error = Assert.ThrowsAsync<IntelligenceTransportException>(async () => await Provider(new ChatServerFixture().Then(status, body), LOCAL).ConverseAsync(Turn()));

            Assert.That((error!.Code, error.IsModelMissing), Is.EqualTo((IntelligenceTransportErrorCode.Rejected, isMissing)));
        }

        [Test]
        public void AConversationThatDoesNotFitIsNotAskedWithLessEffortTest()
        {
            var server = new ChatServerFixture().Then(HttpStatusCode.BadRequest, """{"error":{"code":"context_length_exceeded"}}""");
            var request = Turn();
            request.Reasoning = IntelligenceReasoning.None;

            Assert.ThrowsAsync<IntelligenceTransportException>(async () => await Provider(server, OPENAI).ConverseAsync(request));

            Assert.That(server.Calls, Is.EqualTo(1));
        }

        #endregion

        #region Conversation Tests

        [Test]
        public async Task ThinkingOfAnotherProviderIsNotSentTest()
        {
            var server = new ChatServerFixture();
            var request = Turn();
            request.Messages =
            [
                IntelligenceMessage.User("Weather?"),
                new IntelligenceMessage { Role = IntelligenceRole.Assistant, Parts = [new IntelligenceTextPart("21 °C.")], Continuation = "sig-1", ContinuationProvider = "anthropic" },
                IntelligenceMessage.User("Sure?")
            ];

            await Provider(server, LOCAL).ConverseAsync(request);

            Assert.That(server.RequestJson, Does.Not.Contain("sig-1"));
            Assert.That(JsonDocument.Parse(server.RequestJson).RootElement.GetProperty("messages")[2].GetProperty("content").GetString(), Is.EqualTo("21 °C."));
        }

        #endregion

        #region Model Tests

        [Test]
        public async Task TheModelsAreNamesAndNothingMoreTest()
        {
            const string LIST = """{"object":"list","data":[{"id":"qwen3"},{"id":"gemma4"},{"object":"model"}]}""";
            var server = new ChatServerFixture().Then(HttpStatusCode.OK, LIST);
            var provider = Provider(server, LOCAL, string.Empty);

            var list = await provider.ListAsync();
            var found = await provider.FindAsync("qwen3");

            Assert.Multiple(() =>
            {
                Assert.That(list.Models.Select(model => model.Id), Is.EqualTo(new[] { "gemma4", "qwen3" }));
                Assert.That((server.Method, server.Url!.AbsoluteUri, server.Authorization), Is.EqualTo((HttpMethod.Get, "http://lab-machine.local:11434/v1/models", "Bearer key")));
                Assert.That(list.Models[0].Capabilities.StateOf(IntelligenceCapability.VisionInput), Is.EqualTo(IntelligenceCapabilityState.Unknown));
                Assert.That(found!.ContextTokens, Is.Null);
            });
            Assert.That(await provider.FindAsync("none"), Is.Null);
            Assert.That((await Provider(new ChatServerFixture().Then(HttpStatusCode.OK, LIST), LOCAL, "gemma4").FindAsync(null))!.Id, Is.EqualTo("gemma4"), "with no name it is the connection's");
        }

        [Test]
        public async Task AServiceThatDoesNotListSaysWhyTest()
        {
            var refused = await Provider(new ChatServerFixture().Then(HttpStatusCode.Unauthorized, "{}"), OPENAI).ListAsync();
            var away = await Provider(new ChatServerFixture().ThenDrop(), LOCAL).ListAsync();
            var page = await Provider(new ChatServerFixture().Then(HttpStatusCode.OK, "<html>"), LOCAL).ListAsync();
            var other = await Provider(new ChatServerFixture().Then(HttpStatusCode.OK, "[]"), LOCAL).ListAsync();
            var nowhere = await Provider(new ChatServerFixture(), "ftp://models").ListAsync();

            Assert.That((refused.Error, refused.StatusCode), Is.EqualTo((IntelligenceTransportErrorCode.AccessDenied, 401)));
            Assert.That(away.Error, Is.EqualTo(IntelligenceTransportErrorCode.Network));
            Assert.That((page.IsUnreadable, other.IsUnreadable), Is.EqualTo((true, true)));
            Assert.That(nowhere.Error, Is.EqualTo(IntelligenceTransportErrorCode.NotConfigured));
        }

        [TestCase(OPENAI, true)]
        [TestCase(LOCAL, false)]
        [TestCase(null, true)]
        public void AConnectionSaysWhetherItLeavesTheNetworkTest(string? url, bool isHosted)
        {
            Assert.That(Provider(new ChatServerFixture(), url).Descriptor.IsHosted, Is.EqualTo(isHosted));
        }

        #endregion

        #region Tools

        private static IntelligenceProviderOpenAI Provider(ChatServerFixture server, string? baseUrl, string model = "test-model")
        {
            return new IntelligenceProviderOpenAI(new IntelligenceConnection { BaseUrl = baseUrl, ModelId = model, MaximumRetries = 1 },
                new IntelligenceKeySourceFixed("key"), new HttpClient(server), null, (_, _) => Task.CompletedTask, IntelligenceProviderOpenAI.MAXIMUM_RESPONSE_BYTES);
        }

        private static IntelligenceConversationRequest Turn()
        {
            return new IntelligenceConversationRequest { Label = "chat", Instructions = "You answer.", MaximumOutputTokens = 500, Messages = [IntelligenceMessage.User("Weather?")] };
        }

        #endregion
    }
}
