using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using OutWit.Shared.Intelligence.Provider.Anthropic.Tests.Fixtures;
using OutWit.Shared.Intelligence.Providers.Exceptions;
using OutWit.Shared.Intelligence.Providers.Interfaces;
using OutWit.Shared.Intelligence.Providers.Model;

namespace OutWit.Shared.Intelligence.Provider.Anthropic.Tests
{
    [TestFixture]
    public sealed class IntelligenceProviderAnthropicTests
    {
        #region Constants

        private const string KEY = "test-api-key-not-real";

        #endregion

        #region Request Tests

        [Test]
        public async Task RequestsUseTheOfficialEndpointStructuredOutputAndTheSourcesKeyTest()
        {
            var handler = new HttpMessageHandlerFixture();
            var keys = new KeySourceFixture(KEY);
            var response = await Provider(handler, keys: keys).SendAsync(Request());
            using var body = JsonDocument.Parse(handler.RequestJson);
            var root = body.RootElement;
            Assert.Multiple(() =>
            {
                Assert.That(handler.Url!.AbsoluteUri, Is.EqualTo("https://api.anthropic.com/v1/messages"));
                // From API version 2026-10-21 the official SDK sends API keys as a bearer credential.
                Assert.That(handler.Authorization, Is.EqualTo("Bearer " + KEY));
                Assert.That(handler.ApiKey, Is.Empty);
                Assert.That(handler.Version, Is.Not.Empty);
                Assert.That(handler.RequestJson, Does.Not.Contain(KEY));
                Assert.That(keys.Reads, Is.EqualTo(1));
                Assert.That(root.GetProperty("model").GetString(), Is.EqualTo("claude-sonnet-5-5"));
                Assert.That(root.GetProperty("max_tokens").GetInt32(), Is.EqualTo(2400));
                Assert.That(root.GetProperty("system").GetString(), Is.EqualTo("The caller's instructions"));
                Assert.That(root.GetProperty("messages")[0].GetProperty("content").GetString(), Is.EqualTo("""{"task":"storage"}"""));
                Assert.That(root.GetProperty("output_config").GetProperty("format").GetProperty("type").GetString(), Is.EqualTo("json_schema"));
                Assert.That(root.GetProperty("thinking").GetProperty("type").GetString(), Is.EqualTo("between_tools"));
                Assert.That(response.Stop, Is.EqualTo(IntelligenceStopKind.Complete));
                Assert.That(response.Text, Is.EqualTo(handler.StructuredJson));
                Assert.That(response.ModelId, Is.EqualTo("observed-claude-model"));
                Assert.That(response.InputTokens, Is.EqualTo(42));
                Assert.That(response.OutputTokens, Is.EqualTo(17));
            });
        }

        [Test]
        public async Task AConnectionsBaseUrlIsUsedInsteadOfTheVendorsTest()
        {
            var handler = new HttpMessageHandlerFixture();
            await Provider(handler, baseUrl: "https://claude-gateway.example").SendAsync(Request());
            Assert.That(handler.Url!.AbsoluteUri, Is.EqualTo("https://claude-gateway.example/v1/messages"));
        }

        [Test]
        public async Task ARequestsModelReplacesTheConnectionsAndOlderModelsGetNoThinkingSettingTest()
        {
            var handler = new HttpMessageHandlerFixture();
            var request = Request();
            request.ModelId = "claude-sonnet-4-6";
            await Provider(handler).SendAsync(request);
            using var body = JsonDocument.Parse(handler.RequestJson);
            Assert.That(body.RootElement.GetProperty("model").GetString(), Is.EqualTo("claude-sonnet-4-6"));
            Assert.That(body.RootElement.TryGetProperty("thinking", out _), Is.False);
        }

        // Thinking counts against the answer's output limit, so every model that thinks by default is asked to think least.
        [TestCase("claude-sonnet-5-5", "between_tools", null)]
        [TestCase("claude-sonnet-5-5-20261015", "between_tools", null)]
        [TestCase("claude-sonnet-5", "disabled", null)]
        [TestCase("claude-opus-5", "disabled", null)]
        [TestCase("claude-haiku-5-5", "disabled", null)]
        [TestCase("claude-opus-5-5", null, "low")]
        [TestCase("claude-opus-5-6", null, "low")]
        [TestCase("claude-sonnet-5-6", null, "low")]
        [TestCase("claude-fable-5-2", null, "low")]
        [TestCase("claude-mythos-5-1", null, "low")]
        [TestCase("claude-opus-4-8", null, null)]
        [TestCase("claude-haiku-4-5", null, null)]
        [TestCase("claude-opus-5-5-preview", null, null)]
        public async Task EachModelThinksLeastWithinTheAnswerLimitTest(string model, string? thinking, string? effort)
        {
            await AssertThinking(model, IntelligenceReasoning.Default, thinking, effort);
            await AssertThinking(model, IntelligenceReasoning.None, thinking, effort);
        }

        [TestCase(IntelligenceReasoning.Low, "low")]
        [TestCase(IntelligenceReasoning.Medium, "medium")]
        [TestCase(IntelligenceReasoning.High, "high")]
        public async Task AnEffortTheCallerAsksForIsClaudesOwnAndTheModelsThinkingStaysTest(IntelligenceReasoning reasoning, string effort)
        {
            foreach (var model in new[] { "claude-sonnet-5-5", "claude-haiku-5-5", "claude-opus-5-5" })
                await AssertThinking(model, reasoning, null, effort);
        }

        [Test]
        public async Task NoSamplingParameterIsSentForClaudesApiTakesNoneTest()
        {
            var handler = new HttpMessageHandlerFixture();
            var request = Request();
            request.Temperature = 0.7;
            request.Seed = 7;
            await Provider(handler).SendAsync(request);
            using var body = JsonDocument.Parse(handler.RequestJson);
            Assert.That(new[] { "temperature", "seed", "top_p", "top_k" }.Where(name => body.RootElement.TryGetProperty(name, out _)), Is.Empty);
        }

        [Test]
        public void AReasoningThatIsNotOneOfTheContractsIsAnArgumentErrorTest()
        {
            var handler = new HttpMessageHandlerFixture();
            var request = Request();
            request.Reasoning = (IntelligenceReasoning)9;
            Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () => await Provider(handler).SendAsync(request));
            Assert.That(handler.RequestJson, Is.Null.Or.Empty, "nothing sent");
        }

        private static async Task AssertThinking(string model, IntelligenceReasoning reasoning, string? thinking, string? effort)
        {
            var handler = new HttpMessageHandlerFixture();
            var request = Request();
            request.ModelId = model;
            request.Reasoning = reasoning;
            await Provider(handler).SendAsync(request);
            using var body = JsonDocument.Parse(handler.RequestJson);
            var root = body.RootElement;
            var output = root.GetProperty("output_config");
            Assert.Multiple(() =>
            {
                Assert.That(root.TryGetProperty("thinking", out var sent) ? sent.GetProperty("type").GetString() : null, Is.EqualTo(thinking), $"{model}, {reasoning}");
                Assert.That(output.TryGetProperty("effort", out var level) ? level.GetString() : null, Is.EqualTo(effort), $"{model}, {reasoning}");
                Assert.That(output.GetProperty("format").GetProperty("type").GetString(), Is.EqualTo("json_schema"), "the answer's schema stays");
            });
        }

        [Test]
        public async Task ARequestWithoutASchemaAsksForNoFormatTest()
        {
            var handler = new HttpMessageHandlerFixture();
            var request = Request();
            request.Schema = string.Empty;
            request.ModelId = "claude-opus-4-8";
            await Provider(handler).SendAsync(request);
            using var body = JsonDocument.Parse(handler.RequestJson);
            Assert.That(body.RootElement.TryGetProperty("output_config", out _), Is.False);
        }

        [Test]
        public async Task ASchemaClaudeWouldRefuseIsSentAsItTakesItTest()
        {
            // A schema written for a server's grammar: an exact count, arguments typed by place, open objects. The
            // API refuses it with HTTP 400 as it is; the SDKs of other languages cut it so before they send.
            var handler = new HttpMessageHandlerFixture();
            var request = Request();
            request.Schema = """
                {"type":"object","properties":{"variants":{"type":"array","minItems":8,"maxItems":8,
                 "items":{"type":"object","properties":{"bug":{"type":"string"},"args":{"type":"array","prefixItems":[{"type":"integer"}],"items":{}}},
                 "required":["bug","args"]}}},"required":["variants"]}
                """;
            await Provider(handler).SendAsync(request);
            using var body = JsonDocument.Parse(handler.RequestJson);
            var schema = body.RootElement.GetProperty("output_config").GetProperty("format").GetProperty("schema");
            var variants = schema.GetProperty("properties").GetProperty("variants");
            var text = schema.GetRawText();
            Assert.Multiple(() =>
            {
                Assert.That(schema.GetProperty("additionalProperties").GetBoolean(), Is.False);
                Assert.That(variants.GetProperty("items").GetProperty("additionalProperties").GetBoolean(), Is.False);
                Assert.That(text, Does.Not.Contain("\"minItems\"").And.Not.Contain("\"maxItems\"").And.Not.Contain("\"prefixItems\""));
                Assert.That(variants.GetProperty("description").GetString(), Is.EqualTo("{maxItems: 8, minItems: 8}"), "the count is said to the model");
                Assert.That(schema.GetProperty("required")[0].GetString(), Is.EqualTo("variants"));
            });
        }

        [Test]
        public async Task ASchemaClaudeTakesIsSentAsItIsTest()
        {
            var handler = new HttpMessageHandlerFixture();
            var request = Request();
            await Provider(handler).SendAsync(request);
            using var body = JsonDocument.Parse(handler.RequestJson);
            using var asked = JsonDocument.Parse(request.Schema);
            Assert.That(body.RootElement.GetProperty("output_config").GetProperty("format").GetProperty("schema").GetRawText(),
                Is.EqualTo(JsonSerializer.Serialize(asked.RootElement)));
        }

        #endregion

        #region Response Tests

        [TestCase("end_turn", IntelligenceStopKind.Complete)]
        [TestCase("max_tokens", IntelligenceStopKind.OutputLimit)]
        [TestCase("refusal", IntelligenceStopKind.Refused)]
        [TestCase("pause_turn", IntelligenceStopKind.Incomplete)]
        [TestCase("sensitive-stop-value", IntelligenceStopKind.Incomplete)]
        public async Task StopReasonsBecomeVendorNeutralCategoriesWithoutLoggingUnknownValuesTest(string stop, IntelligenceStopKind expected)
        {
            var handler = new HttpMessageHandlerFixture { StopReason = stop, StructuredJson = "{\"queries\":[\"unfinished-sensitive-content" };
            var logger = new LoggerFixture();
            var response = await Provider(handler, logger: logger).SendAsync(Request());
            var log = string.Join('\n', logger.Entries);
            Assert.Multiple(() =>
            {
                Assert.That(response.Stop, Is.EqualTo(expected));
                Assert.That(log, Does.Contain(stop == "sensitive-stop-value" ? "stop unknown" : "stop " + stop));
                Assert.That(log, Does.Contain("output 17"));
                Assert.That(log, Does.Not.Contain("sensitive-stop-value"));
                Assert.That(log, Does.Not.Contain("unfinished-sensitive-content"));
                Assert.That(log, Does.Not.Contain(KEY));
                Assert.That(log, Does.Not.Contain("The caller's instructions"));
            });
        }

        [TestCase(0)]
        [TestCase(2)]
        public async Task OnlyASingleTextPartIsReturnedAsTheAnswerTest(int blocks)
        {
            var handler = new HttpMessageHandlerFixture { TextBlocks = blocks };
            var response = await Provider(handler).SendAsync(Request());
            Assert.That(response.Text, Is.Null);
        }

        [Test]
        public void AnUnreadableEnvelopeHasItsOwnFailureWithoutTheServicesTextTest()
        {
            var handler = new HttpMessageHandlerFixture { RawResponse = "sensitive-not-json" };
            var error = Assert.ThrowsAsync<IntelligenceEnvelopeException>(async () => await Provider(handler).SendAsync(Request("refinement")));
            Assert.That(error!.Label, Is.EqualTo("refinement"));
            Assert.That(error.ToString(), Does.Not.Contain("sensitive-not-json"));
        }

        #endregion

        #region Failure Tests

        [Test]
        public void AMissingKeyStopsBeforeAnyRequestTest()
        {
            var handler = new HttpMessageHandlerFixture();
            var error = Assert.ThrowsAsync<IntelligenceTransportException>(async () => await Provider(handler, keys: new KeySourceFixture(null)).SendAsync(Request()));
            Assert.That(error!.Code, Is.EqualTo(IntelligenceTransportErrorCode.NotConfigured));
            Assert.That(handler.Calls, Is.Zero);
        }

        [Test]
        public void AnUnusableConnectionOrAMalformedModelStopsBeforeAnyRequestTest()
        {
            var handler = new HttpMessageHandlerFixture();
            var request = Request();
            request.ModelId = "claude sonnet";
            Assert.Multiple(() =>
            {
                Assert.That(Assert.ThrowsAsync<IntelligenceTransportException>(async () => await Provider(handler, retries: 11).SendAsync(Request()))!.Code,
                    Is.EqualTo(IntelligenceTransportErrorCode.NotConfigured));
                Assert.That(Assert.ThrowsAsync<IntelligenceTransportException>(async () => await Provider(handler, baseUrl: "not a url").SendAsync(Request()))!.Code,
                    Is.EqualTo(IntelligenceTransportErrorCode.NotConfigured));
                Assert.That(Assert.ThrowsAsync<IntelligenceTransportException>(async () => await Provider(handler).SendAsync(request))!.Code,
                    Is.EqualTo(IntelligenceTransportErrorCode.NotConfigured));
                Assert.That(handler.Calls, Is.Zero);
            });
        }

        [Test]
        public void ACallersMistakeIsAnArgumentErrorAndSendsNothingTest()
        {
            var handler = new HttpMessageHandlerFixture();
            var schema = Request();
            schema.Schema = "not json";
            var limit = Request();
            limit.MaximumOutputTokens = IntelligenceProviderAnthropic.MAXIMUM_OUTPUT_TOKENS + 1;
            Assert.Multiple(() =>
            {
                Assert.ThrowsAsync<ArgumentException>(async () => await Provider(handler).SendAsync(schema));
                Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () => await Provider(handler).SendAsync(limit));
                Assert.That(handler.Calls, Is.Zero);
            });
        }

        [Test]
        public async Task AnOverloadedServiceIsRetriedBeforeTheAnswerIsReturnedTest()
        {
            var handler = new HttpMessageHandlerFixture();
            handler.StatusSequence.Enqueue((HttpStatusCode)529);
            var response = await Provider(handler).SendAsync(Request());
            Assert.That(handler.Calls, Is.EqualTo(2));
            Assert.That(response.Stop, Is.EqualTo(IntelligenceStopKind.Complete));
        }

        [TestCase(HttpStatusCode.Unauthorized, IntelligenceTransportErrorCode.AccessDenied)]
        [TestCase(HttpStatusCode.Forbidden, IntelligenceTransportErrorCode.AccessDenied)]
        [TestCase(HttpStatusCode.NotFound, IntelligenceTransportErrorCode.Rejected)]
        [TestCase(HttpStatusCode.TooManyRequests, IntelligenceTransportErrorCode.Throttled)]
        [TestCase(HttpStatusCode.InternalServerError, IntelligenceTransportErrorCode.Unavailable)]
        public void ServiceFailuresBecomeCategoriesWithoutTheVendorsBodyTest(HttpStatusCode status, IntelligenceTransportErrorCode expected)
        {
            var handler = new HttpMessageHandlerFixture { Status = status, RawResponse = "sensitive-server-detail" };
            var error = Assert.ThrowsAsync<IntelligenceTransportException>(async () => await Provider(handler, retries: 0).SendAsync(Request("evaluation")));
            Assert.Multiple(() =>
            {
                Assert.That(error!.Code, Is.EqualTo(expected));
                Assert.That(error.Label, Is.EqualTo("evaluation"));
                Assert.That(error.StatusCode, Is.EqualTo((int)status));
                Assert.That(error.ToString(), Does.Not.Contain("sensitive-server-detail"));
                Assert.That(handler.Calls, Is.EqualTo(1));
            });
        }

        [Test]
        public void TheConnectionsTimeoutIsATimeoutWhileTheCallersCancellationStaysACancellationTest()
        {
            var timeout = Assert.ThrowsAsync<IntelligenceTransportException>(async () =>
                await Provider(new HttpMessageHandlerFixture { Hang = true }, retries: 0, timeout: TimeSpan.FromMilliseconds(200)).SendAsync(Request()));
            Assert.That(timeout!.Code, Is.EqualTo(IntelligenceTransportErrorCode.Timeout));

            var slow = Provider(new HttpMessageHandlerFixture { Hang = true }, retries: 0, timeout: TimeSpan.FromMinutes(5));
            using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
            Assert.CatchAsync<OperationCanceledException>(async () => await slow.SendAsync(Request(), cancellation.Token));
        }

        #endregion

        #region Factory Tests

        [Test]
        public async Task TheFactoryMakesProvidersOverItsClientAndTheGivenConnectionTest()
        {
            var handler = new HttpMessageHandlerFixture();
            var factory = new IntelligenceProviderFactoryAnthropic(new HttpClient(handler));
            var provider = factory.Create(new IntelligenceConnection { ModelId = "claude-opus-5-5" }, new KeySourceFixture(KEY));
            await provider.SendAsync(Request());
            Assert.Multiple(() =>
            {
                Assert.That(handler.Calls, Is.EqualTo(1));
                Assert.That(provider.ProviderKey, Is.EqualTo("anthropic"));
                Assert.That(provider.Descriptor.DefaultModelId, Is.EqualTo("claude-opus-5-5"));
                Assert.That(factory.RequiresKey, Is.True);
                Assert.That(factory.DefaultBaseUrl, Is.EqualTo("https://api.anthropic.com"));
            });
        }

        [Test]
        public void ThePluginRegistersItsFactoryUnderItsKeyTest()
        {
            var services = new ServiceCollection();
            var plugin = new IntelligenceProviderPluginAnthropic();
            plugin.Initialize(services);
            using var provider = services.BuildServiceProvider();
            var factories = provider.GetServices<IIntelligenceProviderFactory>().ToList();
            Assert.Multiple(() =>
            {
                Assert.That(plugin.Key, Is.EqualTo("anthropic"));
                Assert.That(factories.Select(factory => factory.ProviderKey), Is.EqualTo(new[] { "anthropic" }));
            });
        }

        #endregion

        #region Tools

        private static IntelligenceProviderAnthropic Provider(HttpMessageHandlerFixture handler, KeySourceFixture? keys = null, LoggerFixture? logger = null,
            int retries = 2, TimeSpan? timeout = null, string? baseUrl = null)
        {
            var connection = new IntelligenceConnection
            {
                BaseUrl = baseUrl, ModelId = "claude-sonnet-5-5", MaximumRetries = retries, RequestTimeout = timeout ?? TimeSpan.FromSeconds(90)
            };
            return new IntelligenceProviderAnthropic(connection, keys ?? new KeySourceFixture(KEY), new HttpClient(handler), logger);
        }

        private static IntelligenceRequest Request(string label = "planning")
        {
            return new IntelligenceRequest
            {
                Label = label, Instructions = "The caller's instructions", Content = """{"task":"storage"}""",
                Schema = """{"type":"object","properties":{"queries":{"type":"array","items":{"type":"string"}}},"required":["queries"],"additionalProperties":false}""",
                MaximumOutputTokens = 2400
            };
        }

        #endregion
    }
}
