using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using OutWit.Shared.Intelligence.Provider.OpenAI.Tests.Fixtures;
using OutWit.Shared.Intelligence.Providers;
using OutWit.Shared.Intelligence.Providers.Exceptions;
using OutWit.Shared.Intelligence.Providers.Interfaces;
using OutWit.Shared.Intelligence.Providers.Model;

namespace OutWit.Shared.Intelligence.Provider.OpenAI.Tests
{
    [TestFixture]
    public sealed class IntelligenceProviderOpenAITests
    {
        #region Constants

        private const string KEY = "test-api-key-not-real";
        private const string LOCAL = "http://lab-machine.local:11434/v1/";
        private const string SCHEMA = """{"type":"object","properties":{"queries":{"type":"array","items":{"type":"string"}}},"required":["queries"]}""";

        #endregion

        #region Request Tests

        [Test]
        public async Task ARequestGoesToChatCompletionsWithTheSchemaAndABearerKeyTest()
        {
            var server = new ChatServerFixture();
            var response = await Provider(server, LOCAL, KEY).SendAsync(Request());
            using var body = JsonDocument.Parse(server.RequestJson);
            var root = body.RootElement;
            Assert.Multiple(() =>
            {
                Assert.That(server.Url!.AbsoluteUri, Is.EqualTo("http://lab-machine.local:11434/v1/chat/completions"));
                Assert.That(server.Authorization, Is.EqualTo("Bearer " + KEY));
                Assert.That(server.RequestJson, Does.Not.Contain(KEY));
                Assert.That(root.GetProperty("model").GetString(), Is.EqualTo("gemma-local"));
                Assert.That(root.GetProperty("stream").GetBoolean(), Is.False);
                Assert.That(root.GetProperty("max_tokens").GetInt32(), Is.EqualTo(2400));
                Assert.That(root.TryGetProperty("max_completion_tokens", out _), Is.False);
                Assert.That(root.GetProperty("messages")[0].GetProperty("role").GetString(), Is.EqualTo("system"));
                Assert.That(root.GetProperty("messages")[0].GetProperty("content").GetString(), Is.EqualTo("The caller's instructions"));
                Assert.That(root.GetProperty("messages")[1].GetProperty("role").GetString(), Is.EqualTo("user"));
                Assert.That(root.GetProperty("messages")[1].GetProperty("content").GetString(), Is.EqualTo("""{"task":"storage"}"""));
                var format = root.GetProperty("response_format");
                Assert.That(format.GetProperty("type").GetString(), Is.EqualTo("json_schema"));
                Assert.That(format.GetProperty("json_schema").GetProperty("schema").GetProperty("required")[0].GetString(), Is.EqualTo("queries"));
                Assert.That(response.Stop, Is.EqualTo(IntelligenceStopKind.Complete));
                Assert.That(response.Text, Is.EqualTo("""{"queries":["SQLite .NET"]}"""));
                Assert.That(response.ModelId, Is.EqualTo("observed-model"));
                Assert.That(response.InputTokens, Is.EqualTo(42));
                Assert.That(response.OutputTokens, Is.EqualTo(17));
            });
        }

        [Test]
        public async Task OpenAIsOwnServiceGetsMaxCompletionTokensTest()
        {
            var server = new ChatServerFixture();
            await Provider(server, null, KEY).SendAsync(Request());
            using var body = JsonDocument.Parse(server.RequestJson);
            Assert.Multiple(() =>
            {
                Assert.That(server.Url!.AbsoluteUri, Is.EqualTo("https://api.openai.com/v1/chat/completions"));
                Assert.That(body.RootElement.GetProperty("max_completion_tokens").GetInt32(), Is.EqualTo(2400));
                Assert.That(body.RootElement.TryGetProperty("max_tokens", out _), Is.False);
            });
        }

        [Test]
        public async Task AKeylessServerGetsNoAuthorizationAndAPlainRequestNoSystemOrFormatTest()
        {
            var server = new ChatServerFixture();
            var request = Request();
            request.Instructions = string.Empty;
            request.Schema = string.Empty;
            request.ModelId = "qwen-local";
            await Provider(server, LOCAL, null).SendAsync(request);
            using var body = JsonDocument.Parse(server.RequestJson);
            Assert.Multiple(() =>
            {
                Assert.That(server.Authorization, Is.Null);
                Assert.That(body.RootElement.GetProperty("model").GetString(), Is.EqualTo("qwen-local"));
                Assert.That(body.RootElement.GetProperty("messages").GetArrayLength(), Is.EqualTo(1));
                Assert.That(body.RootElement.TryGetProperty("response_format", out _), Is.False);
            });
        }

        #endregion

        #region Response Tests

        [TestCase("stop", IntelligenceStopKind.Complete, "stop")]
        [TestCase("length", IntelligenceStopKind.OutputLimit, "length")]
        [TestCase("content_filter", IntelligenceStopKind.Refused, "content_filter")]
        [TestCase("tool_calls", IntelligenceStopKind.Incomplete, "tool_calls")]
        [TestCase("sensitive-finish-value", IntelligenceStopKind.Incomplete, "unknown")]
        public async Task FinishReasonsBecomeCategoriesAndLogsHoldNoContentTest(string finish, IntelligenceStopKind expected, string logged)
        {
            var server = new ChatServerFixture().Then(HttpStatusCode.OK, ChatServerFixture.Answer("unfinished-sensitive-content", finish));
            var logger = new LoggerFixture();
            var response = await Provider(server, LOCAL, KEY, logger: logger).SendAsync(Request());
            var log = string.Join('\n', logger.Entries);
            Assert.Multiple(() =>
            {
                Assert.That(response.Stop, Is.EqualTo(expected));
                Assert.That(log, Does.Contain("finish " + logged));
                Assert.That(log, Does.Contain("output 17"));
                Assert.That(log, Does.Not.Contain("sensitive-finish-value"));
                Assert.That(log, Does.Not.Contain("unfinished-sensitive-content"));
                Assert.That(log, Does.Not.Contain(KEY));
                Assert.That(log, Does.Not.Contain("The caller's instructions"));
            });
        }

        [Test]
        public async Task ARefusalIsRefusedWithNoTextTest()
        {
            var server = new ChatServerFixture().Then(HttpStatusCode.OK, ChatServerFixture.Answer(null, "stop", "I can't help with that."));
            var response = await Provider(server, LOCAL, KEY).SendAsync(Request());
            Assert.That(response.Stop, Is.EqualTo(IntelligenceStopKind.Refused));
            Assert.That(response.Text, Is.Null);
        }

        [TestCase("sensitive-not-json")]
        [TestCase("""{"error":"sensitive-no-choices"}""")]
        [TestCase("""{"choices":[]}""")]
        public void AnUnreadableEnvelopeHasItsOwnFailureWithoutTheServicesTextTest(string body)
        {
            var server = new ChatServerFixture().Then(HttpStatusCode.OK, body);
            var error = Assert.ThrowsAsync<IntelligenceEnvelopeException>(async () => await Provider(server, LOCAL, KEY).SendAsync(Request("refinement")));
            Assert.That(error!.Label, Is.EqualTo("refinement"));
            Assert.That(error.ToString(), Does.Not.Contain("sensitive"));
        }

        [Test]
        public void ATooLargeEnvelopeIsNotReadTest()
        {
            var server = new ChatServerFixture().Then(HttpStatusCode.OK, ChatServerFixture.Answer(new string('x', 500)));
            var provider = new IntelligenceProviderOpenAI(Connection(LOCAL), new IntelligenceKeySourceFixed(KEY), new HttpClient(server), null, NoDelay, 200);
            var error = Assert.ThrowsAsync<IntelligenceEnvelopeException>(async () => await provider.SendAsync(Request()));
            Assert.That(error!.Label, Is.EqualTo("planning"));
        }

        #endregion

        #region Retry Tests

        [Test]
        public async Task ARetryAfterSaidAsADateIsHonouredTest()
        {
            var server = new ChatServerFixture()
                .ThenRetryAt(HttpStatusCode.TooManyRequests, "throttled", DateTimeOffset.UtcNow.AddSeconds(20))
                .Then(HttpStatusCode.OK, ChatServerFixture.Answer());
            var delays = new List<TimeSpan>();

            await Provider(server, LOCAL, KEY, retries: 2, delays: delays).SendAsync(Request());

            Assert.That(delays.Single(), Is.InRange(TimeSpan.FromSeconds(10), IntelligenceProviderOpenAI.MAXIMUM_RETRY_AFTER), "the date's wait, not the provider's own backoff");
        }

        [Test]
        public async Task ThrottledAndOverloadedRequestsAreRetriedHonouringRetryAfterTest()
        {
            var server = new ChatServerFixture()
                .Then(HttpStatusCode.TooManyRequests, "sensitive-throttle", retryAfterSeconds: 3)
                .Then(HttpStatusCode.ServiceUnavailable, "sensitive-overload")
                .Then(HttpStatusCode.OK, ChatServerFixture.Answer());
            var delays = new List<TimeSpan>();
            var response = await Provider(server, LOCAL, KEY, retries: 2, delays: delays).SendAsync(Request());
            Assert.Multiple(() =>
            {
                Assert.That(server.Calls, Is.EqualTo(3));
                Assert.That(response.Stop, Is.EqualTo(IntelligenceStopKind.Complete));
                Assert.That(delays, Is.EqualTo(new[] { TimeSpan.FromSeconds(3), TimeSpan.FromMilliseconds(1000) }));
            });
        }

        [Test]
        public void RetriesAreBoundedAndEndInTheirCategoryTest()
        {
            var server = new ChatServerFixture().Then(HttpStatusCode.ServiceUnavailable, "sensitive-overload");
            var error = Assert.ThrowsAsync<IntelligenceTransportException>(async () => await Provider(server, LOCAL, KEY, retries: 1).SendAsync(Request()));
            Assert.Multiple(() =>
            {
                Assert.That(server.Calls, Is.EqualTo(2));
                Assert.That(error!.Code, Is.EqualTo(IntelligenceTransportErrorCode.Unavailable));
                Assert.That(error.StatusCode, Is.EqualTo(503));
                Assert.That(error.ToString(), Does.Not.Contain("sensitive"));
            });
        }

        [Test]
        public void ADroppedConnectionIsRetriedThenANetworkFailureTest()
        {
            var server = new ChatServerFixture().ThenDrop();
            var error = Assert.ThrowsAsync<IntelligenceTransportException>(async () => await Provider(server, LOCAL, KEY, retries: 2).SendAsync(Request()));
            Assert.That(server.Calls, Is.EqualTo(3));
            Assert.That(error!.Code, Is.EqualTo(IntelligenceTransportErrorCode.Network));
        }

        [TestCase(HttpStatusCode.Unauthorized, IntelligenceTransportErrorCode.AccessDenied)]
        [TestCase(HttpStatusCode.Forbidden, IntelligenceTransportErrorCode.AccessDenied)]
        [TestCase(HttpStatusCode.NotFound, IntelligenceTransportErrorCode.Rejected)]
        [TestCase(HttpStatusCode.BadRequest, IntelligenceTransportErrorCode.Rejected)]
        public void ARefusedRequestIsNotRetriedAndCarriesNoVendorBodyTest(HttpStatusCode status, IntelligenceTransportErrorCode expected)
        {
            var server = new ChatServerFixture().Then(status, "sensitive-server-detail");
            var error = Assert.ThrowsAsync<IntelligenceTransportException>(async () => await Provider(server, LOCAL, KEY, retries: 2).SendAsync(Request("evaluation")));
            Assert.Multiple(() =>
            {
                Assert.That(server.Calls, Is.EqualTo(1));
                Assert.That(error!.Code, Is.EqualTo(expected));
                Assert.That(error.Label, Is.EqualTo("evaluation"));
                Assert.That(error.StatusCode, Is.EqualTo((int)status));
                Assert.That(error.ToString(), Does.Not.Contain("sensitive-server-detail"));
            });
        }

        [Test]
        public void TheConnectionsTimeoutIsATimeoutWhileTheCallersCancellationStaysACancellationTest()
        {
            var timeout = Assert.ThrowsAsync<IntelligenceTransportException>(async () =>
                await Provider(new ChatServerFixture { Hang = true }, LOCAL, KEY, retries: 0, timeout: TimeSpan.FromMilliseconds(200)).SendAsync(Request()));
            Assert.That(timeout!.Code, Is.EqualTo(IntelligenceTransportErrorCode.Timeout));

            var slow = Provider(new ChatServerFixture { Hang = true }, LOCAL, KEY, retries: 0, timeout: TimeSpan.FromMinutes(5));
            using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
            Assert.CatchAsync<OperationCanceledException>(async () => await slow.SendAsync(Request(), cancellation.Token));
        }

        #endregion

        #region Configuration Tests

        [Test]
        public void AnUnusableConnectionOrModelOrKeyStopsBeforeAnyRequestTest()
        {
            var server = new ChatServerFixture();
            var model = Request();
            model.ModelId = "gemma local";
            Assert.Multiple(() =>
            {
                Assert.That(Assert.ThrowsAsync<IntelligenceTransportException>(async () => await Provider(server, "ftp://lab/v1", KEY).SendAsync(Request()))!.Code,
                    Is.EqualTo(IntelligenceTransportErrorCode.NotConfigured));
                Assert.That(Assert.ThrowsAsync<IntelligenceTransportException>(async () => await Provider(server, LOCAL, KEY).SendAsync(model))!.Code,
                    Is.EqualTo(IntelligenceTransportErrorCode.NotConfigured));
                Assert.That(Assert.ThrowsAsync<IntelligenceTransportException>(async () => await Provider(server, LOCAL, "key\nwith a break").SendAsync(Request()))!.Code,
                    Is.EqualTo(IntelligenceTransportErrorCode.NotConfigured));
                Assert.That(server.Calls, Is.Zero);
            });
        }

        [Test]
        public void ACallersMistakeIsAnArgumentErrorAndSendsNothingTest()
        {
            var server = new ChatServerFixture();
            var schema = Request();
            schema.Schema = "[1, 2]";
            var limit = Request();
            limit.MaximumOutputTokens = 0;
            var negative = Request();
            negative.Temperature = -0.1;
            var infinite = Request();
            infinite.Temperature = double.PositiveInfinity;
            var reasoning = Request();
            reasoning.Reasoning = (IntelligenceReasoning)9;
            Assert.Multiple(() =>
            {
                Assert.ThrowsAsync<ArgumentException>(async () => await Provider(server, LOCAL, KEY).SendAsync(schema));
                Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () => await Provider(server, LOCAL, KEY).SendAsync(limit));
                Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () => await Provider(server, LOCAL, KEY).SendAsync(negative));
                Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () => await Provider(server, LOCAL, KEY).SendAsync(infinite));
                Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () => await Provider(server, LOCAL, KEY).SendAsync(reasoning));
                Assert.That(server.Calls, Is.Zero);
            });
        }

        [TestCase(IntelligenceReasoning.None, "none")]
        [TestCase(IntelligenceReasoning.Low, "low")]
        [TestCase(IntelligenceReasoning.Medium, "medium")]
        [TestCase(IntelligenceReasoning.High, "high")]
        public async Task ARequestsReasoningTemperatureAndSeedAreTheProtocolsOwnTest(IntelligenceReasoning reasoning, string effort)
        {
            var server = new ChatServerFixture();
            var request = Request();
            request.Reasoning = reasoning;
            request.Temperature = 0.7;
            request.Seed = 20261124;
            await Provider(server, LOCAL, KEY).SendAsync(request);
            using var body = JsonDocument.Parse(server.RequestJson);
            var root = body.RootElement;
            Assert.Multiple(() =>
            {
                Assert.That(root.GetProperty("reasoning_effort").GetString(), Is.EqualTo(effort));
                Assert.That(root.GetProperty("temperature").GetDouble(), Is.EqualTo(0.7));
                Assert.That(root.GetProperty("seed").GetInt32(), Is.EqualTo(20261124));
            });
        }

        [Test]
        public async Task NoThinkingAtOpenAIsOwnServiceGoesWithTheLeastEffortTheModelTakesTest()
        {
            var server = new ChatServerFixture().Then(HttpStatusCode.BadRequest, """{"error":{"message":"Unsupported value: 'none'"}}""").Then(HttpStatusCode.OK, ChatServerFixture.Answer());
            var request = Request();
            request.Reasoning = IntelligenceReasoning.None;

            var response = await Provider(server, null, KEY).SendAsync(request);

            Assert.Multiple(() =>
            {
                Assert.That(Efforts(server), Is.EqualTo(new[] { "none", "minimal" }), "gpt-5 takes minimal where gpt-5.1 takes none");
                Assert.That(response.Stop, Is.EqualTo(IntelligenceStopKind.Complete));
            });
        }

        [Test]
        public void NoThinkingRefusedAtEveryLeastEffortEndsInTheRefusalTest()
        {
            var server = new ChatServerFixture().Then(HttpStatusCode.BadRequest, "{}");
            var request = Request();
            request.Reasoning = IntelligenceReasoning.None;

            var refused = Assert.ThrowsAsync<IntelligenceTransportException>(async () => await Provider(server, null, KEY).SendAsync(request));

            Assert.Multiple(() =>
            {
                Assert.That((refused!.Code, refused.StatusCode), Is.EqualTo((IntelligenceTransportErrorCode.Rejected, (int?)400)));
                Assert.That(Efforts(server), Is.EqualTo(new[] { "none", "minimal", "low", "(none)" }), "at last no effort is named, for a model that does not think");
            });
        }

        [TestCase(LOCAL, IntelligenceReasoning.None)]
        [TestCase(null, IntelligenceReasoning.Medium)]
        public void AnyOtherRefusalIsTheRefusalAtOnceTest(string? baseUrl, IntelligenceReasoning reasoning)
        {
            var server = new ChatServerFixture().Then(HttpStatusCode.BadRequest, "{}");
            var request = Request();
            request.Reasoning = reasoning;

            Assert.ThrowsAsync<IntelligenceTransportException>(async () => await Provider(server, baseUrl, KEY).SendAsync(request));
            Assert.That(server.Calls, Is.EqualTo(1), "a lab's server takes none; a refused effort the caller chose is the caller's");
        }

        [Test]
        public async Task ARequestThatSaysNothingOfThemSendsNoReasoningTemperatureOrSeedTest()
        {
            var server = new ChatServerFixture();
            await Provider(server, LOCAL, KEY).SendAsync(Request());
            using var body = JsonDocument.Parse(server.RequestJson);
            Assert.That(new[] { "reasoning_effort", "temperature", "seed" }.Where(name => body.RootElement.TryGetProperty(name, out _)), Is.Empty);
        }

        [Test]
        public async Task TheFactoryMakesKeylessProvidersOverItsClientTest()
        {
            var server = new ChatServerFixture();
            var factory = new IntelligenceProviderFactoryOpenAI(new HttpClient(server));
            var provider = factory.Create(Connection(LOCAL), IntelligenceKeySourceFixed.NONE);
            await provider.SendAsync(Request());
            Assert.Multiple(() =>
            {
                Assert.That(server.Calls, Is.EqualTo(1));
                Assert.That(provider.ProviderKey, Is.EqualTo("openai"));
                Assert.That(provider.Descriptor.DefaultModelId, Is.EqualTo("gemma-local"));
                Assert.That(factory.RequiresKey, Is.False);
                Assert.That(factory.DefaultBaseUrl, Is.EqualTo("https://api.openai.com/v1"));
            });
        }

        [Test]
        public void ThePluginRegistersItsFactoryUnderItsKeyTest()
        {
            var services = new ServiceCollection();
            var plugin = new IntelligenceProviderPluginOpenAI();
            plugin.Initialize(services);
            using var provider = services.BuildServiceProvider();
            Assert.That(plugin.Key, Is.EqualTo("openai"));
            Assert.That(provider.GetServices<IIntelligenceProviderFactory>().Select(factory => factory.ProviderKey), Is.EqualTo(new[] { "openai" }));
        }

        #endregion

        #region Tools

        private static Task NoDelay(TimeSpan delay, CancellationToken cancellationToken) => Task.CompletedTask;

        private static string[] Efforts(ChatServerFixture server)
        {
            return server.Requests.Select(json =>
            {
                using var body = JsonDocument.Parse(json);
                return body.RootElement.TryGetProperty("reasoning_effort", out var effort) ? effort.GetString() ?? "" : "(none)";
            }).ToArray();
        }

        private static IntelligenceConnection Connection(string? baseUrl, int retries = 2, TimeSpan? timeout = null)
        {
            return new IntelligenceConnection { BaseUrl = baseUrl, ModelId = "gemma-local", MaximumRetries = retries, RequestTimeout = timeout ?? TimeSpan.FromSeconds(90) };
        }

        private static IntelligenceProviderOpenAI Provider(ChatServerFixture server, string? baseUrl, string? key, LoggerFixture? logger = null,
            int retries = 2, TimeSpan? timeout = null, List<TimeSpan>? delays = null)
        {
            Func<TimeSpan, CancellationToken, Task> delay = (wait, _) =>
            {
                delays?.Add(wait);
                return Task.CompletedTask;
            };
            return new IntelligenceProviderOpenAI(Connection(baseUrl, retries, timeout), new IntelligenceKeySourceFixed(key), new HttpClient(server), logger,
                delay, IntelligenceProviderOpenAI.MAXIMUM_RESPONSE_BYTES);
        }

        private static IntelligenceRequest Request(string label = "planning")
        {
            return new IntelligenceRequest
            {
                Label = label, Instructions = "The caller's instructions", Content = """{"task":"storage"}""", Schema = SCHEMA, MaximumOutputTokens = 2400
            };
        }

        #endregion
    }
}
