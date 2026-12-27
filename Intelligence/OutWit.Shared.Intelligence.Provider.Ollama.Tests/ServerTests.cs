using System.Net;
using Microsoft.Extensions.DependencyInjection;
using OutWit.Shared.Intelligence.Provider.Ollama.Tests.Fixtures;
using OutWit.Shared.Intelligence.Providers.Exceptions;
using OutWit.Shared.Intelligence.Providers.Interfaces;
using OutWit.Shared.Intelligence.Providers.Model;

namespace OutWit.Shared.Intelligence.Provider.Ollama.Tests
{
    /// <summary>
    /// The states of a server and of its models: away, without the model, with one that cannot do what is asked, or that runs
    /// somewhere else; and what a host learns of them before a turn.
    /// </summary>
    [TestFixture]
    public sealed class ServerTests
    {
        #region State Tests

        [Test]
        public void AModelNotInstalledIsSaidToBeTest()
        {
            var server = new OllamaServerFixture { Show = (HttpStatusCode.NotFound, """{"error":"model 'gemma4:12b' not found"}""") };

            var error = Assert.ThrowsAsync<IntelligenceTransportException>(async () => await server.Provider().ConverseAsync(ConversationTests.Turn()));

            Assert.That((error!.IsModelMissing, error.StatusCode, error.Message), Is.EqualTo((true, (int?)404, "The model service did not complete the request.")));
            Assert.That(server.Chats, Is.Empty);
        }

        [TestCase("request (18921 tokens) exceeds the available context size (2048 tokens), try increasing it")]
        [TestCase("the prompt is longer than the context length currently available to the model; shorten the prompt, adjust the context length in settings, or use a model with a longer context length")]
        public void AConversationThatDoesNotFitIsRefusedTest(string words)
        {
            var logger = new LoggerFixture();
            var server = new OllamaServerFixture().Then($$"""{"error":"{{words}}"}""", HttpStatusCode.BadRequest);

            var error = Assert.ThrowsAsync<IntelligenceTransportException>(async () => await server.Provider(key: "secret", logger: logger).ConverseAsync(ConversationTests.Turn()));

            Assert.That((error!.IsContextFull, error.IsModelMissing), Is.EqualTo((true, false)));
            Assert.That(string.Join("\n", logger.Entries), Does.Not.Contain("context").And.Not.Contain("secret").And.Not.Contain("Weather"));
        }

        [Test]
        public async Task AServerThatIsAwayIsSaidToBeTest()
        {
            var server = new OllamaServerFixture { IsAway = true };

            var error = Assert.ThrowsAsync<IntelligenceTransportException>(async () => await server.Provider().ConverseAsync(ConversationTests.Turn()));

            Assert.That(error!.Code, Is.EqualTo(IntelligenceTransportErrorCode.Network));
            Assert.That((await server.Provider().ListAsync()).Error, Is.EqualTo(IntelligenceTransportErrorCode.Network));
            Assert.That(await server.Provider().FindAsync("gemma4:12b"), Is.Null);
        }

        [Test]
        public void WhatTheModelCannotDoIsNotAskedOfItTest()
        {
            var server = new OllamaServerFixture { Show = (HttpStatusCode.OK, """{"capabilities":["completion"]}""") };
            var picture = ConversationTests.Turn();
            picture.Tools = [];
            picture.Messages = [new IntelligenceMessage { Role = IntelligenceRole.User, Parts = [new IntelligenceImagePart("image/png", [1])] }];
            var chosen = ConversationTests.Turn();
            chosen.ToolChoice = IntelligenceToolChoice.REQUIRED;
            var shaped = ConversationTests.Turn();
            shaped.AnswerSchema = "{}";

            Assert.Multiple(() =>
            {
                Assert.That(Missing(server, ConversationTests.Turn()), Is.EqualTo(IntelligenceCapability.ToolCalling));
                Assert.That(Missing(server, picture), Is.EqualTo(IntelligenceCapability.VisionInput));
                Assert.That(Missing(server, chosen), Is.EqualTo(IntelligenceCapability.ToolChoice));
                Assert.That(Missing(server, shaped), Is.EqualTo(IntelligenceCapability.StructuredOutputWithTools));
                Assert.That(server.Chats, Is.Empty);
            });
        }

        [Test]
        public async Task ATurnThatMayCallNoToolIsOfferedNoneTest()
        {
            var server = new OllamaServerFixture { Show = (HttpStatusCode.OK, """{"capabilities":["completion"]}""") };
            var request = ConversationTests.Turn();
            request.ToolChoice = IntelligenceToolChoice.NONE;

            await server.Provider().ConverseAsync(request);

            Assert.That(server.Chats.Single().TryGetProperty("tools", out _), Is.False);
        }

        #endregion

        #region Address Tests

        [TestCase(null, "http://127.0.0.1:11434")]
        [TestCase("http://lab-machine:11434/", "http://lab-machine:11434")]
        [TestCase("http://lab-machine:11434/v1", "http://lab-machine:11434")]
        [TestCase("http://lab-machine:11434/api/", "http://lab-machine:11434")]
        public async Task AServerIsFoundByItsAddressTest(string? url, string expected)
        {
            var server = new OllamaServerFixture();
            var provider = server.Provider(new IntelligenceConnection { ModelId = "gemma4:12b", BaseUrl = url }, "for-the-proxy");

            await provider.ConverseAsync(ConversationTests.Turn());

            Assert.That((server.Server, server.Paths[^1], server.Authorization), Is.EqualTo((expected, "/api/chat", "Bearer for-the-proxy")));
            Assert.That(provider.Descriptor.IsHosted, Is.False);
        }

        [TestCase("gpt-oss:120b-cloud", true)]
        [TestCase("minimax-m2:cloud", true)]
        [TestCase("gemma4:12b", false)]
        [TestCase("cloud-words", false)]
        [TestCase("host:5000/library/cloud", false)]
        public void AModelOfOllamasCloudIsHostedTest(string model, bool isHosted)
        {
            Assert.That(new OllamaServerFixture().Provider(new IntelligenceConnection { ModelId = model }).Descriptor.IsHosted, Is.EqualTo(isHosted));
        }

        [Test]
        public async Task AModelPassedOnIsAskedOnlyWhenTheHostKnowsTest()
        {
            var server = new OllamaServerFixture { Show = (HttpStatusCode.OK, """{"capabilities":["completion","tools"],"remote_host":"https://ollama.com:443"}""") };

            var error = Assert.ThrowsAsync<IntelligenceTransportException>(async () => await server.Provider().ConverseAsync(ConversationTests.Turn()));
            Assert.That(error!.Code, Is.EqualTo(IntelligenceTransportErrorCode.Rejected));
            Assert.That(server.Chats, Is.Empty, "a server of one's own that passes the model on");

            await server.Provider(new IntelligenceConnection { ModelId = "gpt-oss:120b-cloud" }).ConverseAsync(ConversationTests.Turn());
            Assert.That(server.Chats, Has.Count.EqualTo(1), "a name that says so");
            Assert.That(server.Paths, Has.None.EqualTo("/api/ps"), "and nothing to load");
        }

        #endregion

        #region Model Tests

        [Test]
        public async Task TheModelsAreListedWithWhatTheyCanDoTest()
        {
            var list = await new OllamaServerFixture().Provider(new IntelligenceConnection()).ListAsync();

            var (gemma, cloud, qwen, words) = (list.Models[0], list.Models[1], list.Models[2], list.Models[3]);
            Assert.Multiple(() =>
            {
                Assert.That(list.Models.Select(model => model.Id), Is.EqualTo(new[] { "gemma4:12b", "gpt-oss:120b-cloud", "qwen3:4b", "words:latest" }));
                Assert.That((gemma.ContextTokens, gemma.SizeBytes, gemma.IsLoaded, gemma.IsRemote), Is.EqualTo(((int?)131072, (long?)8021618941, (bool?)true, (bool?)false)));
                Assert.That((qwen.IsLoaded, cloud.IsRemote), Is.EqualTo(((bool?)false, (bool?)true)));
                Assert.That(gemma.Capabilities.Supports(IntelligenceCapability.ImageToolResults), Is.True);
                Assert.That(gemma.Capabilities.SourceOf(IntelligenceCapability.VisionInput), Is.EqualTo(IntelligenceCapabilitySource.EndpointReported));
                Assert.That(qwen.Capabilities.StateOf(IntelligenceCapability.VisionInput), Is.EqualTo(IntelligenceCapabilityState.Unsupported));
                Assert.That(words.Capabilities.StateOf(IntelligenceCapability.Conversation), Is.EqualTo(IntelligenceCapabilityState.Unsupported), "a model that makes numbers of words");
            });
        }

        [Test]
        public async Task AModelFoundIsKnownFromThenOnTest()
        {
            var server = new OllamaServerFixture();
            var provider = server.Provider();
            Assert.That(provider.Capabilities.StateOf(IntelligenceCapability.VisionInput), Is.EqualTo(IntelligenceCapabilityState.Unknown), "no one asked yet");

            var found = (await provider.FindAsync("gemma4:12b"))!;
            await provider.ConverseAsync(ConversationTests.Turn());

            Assert.That((found.ContextTokens, found.SizeBytes, found.IsLoaded), Is.EqualTo(((int?)262144, (long?)8021618941, (bool?)true)));
            Assert.That(provider.Capabilities.Supports(IntelligenceCapability.VisionInput), Is.True);
            Assert.That(server.Paths.Count(path => path == "/api/show"), Is.EqualTo(1));
        }

        [TestCase(8192, """{"models":[{"name":"gemma4:12b","context_length":4096}]}""", 8192)]
        [TestCase(null, """{"models":[{"name":"gemma4:12b","context_length":4096}]}""", 4096)]
        [TestCase(null, """{"models":[]}""", null)]
        public async Task WhatARequestGetsOfTheContextIsSaidTest(int? asked, string loaded, int? given)
        {
            var server = new OllamaServerFixture { Loaded = (HttpStatusCode.OK, loaded) };

            var found = (await server.Provider(new IntelligenceConnection { ModelId = "gemma4:12b", ContextTokens = asked, MaximumRetries = 0 }).FindAsync(null))!;

            Assert.That((found.Id, found.ContextTokens, found.GivenContextTokens), Is.EqualTo(("gemma4:12b", (int?)262144, given)), "the connection's model, and what the connection gets of it");
        }

        [Test]
        public void ASummaryOfTheServicesOwnIsNotAskedForTest()
        {
            var server = new OllamaServerFixture();
            var request = ConversationTests.Turn();
            request.IsCompaction = true;

            var error = Assert.ThrowsAsync<IntelligenceCapabilityException>(async () => await server.Provider().ConverseAsync(request));

            Assert.That(error!.Capability, Is.EqualTo(IntelligenceCapability.Compaction));
            Assert.That(server.Chats, Is.Empty);
        }

        [Test]
        public async Task AServerThatDoesNotListSaysWhyTest()
        {
            var refused = await new OllamaServerFixture { Tags = (HttpStatusCode.Unauthorized, "{}") }.Provider().ListAsync();
            var other = await new OllamaServerFixture { Tags = (HttpStatusCode.OK, "{}") }.Provider().ListAsync();
            var quiet = await new OllamaServerFixture { Loaded = (HttpStatusCode.NotFound, "404 page not found") }.Provider().ListAsync();

            Assert.That((refused.Error, refused.StatusCode), Is.EqualTo((IntelligenceTransportErrorCode.AccessDenied, 401)));
            Assert.That(other.IsUnreadable, Is.True);
            Assert.That(quiet.Models[0].IsLoaded, Is.Null, "a server that does not say which are loaded still lists them");
        }

        #endregion

        #region Plugin Tests

        [Test]
        public void ThePluginRegistersItsFactoryTest()
        {
            var services = new ServiceCollection();
            var plugin = new IntelligenceProviderPluginOllama();
            plugin.Initialize(services);

            var factory = services.BuildServiceProvider().GetRequiredService<IIntelligenceProviderFactory>();

            Assert.That((plugin.Key, factory.ProviderKey, factory.DisplayName, factory.RequiresKey, factory.DefaultBaseUrl), Is.EqualTo(("ollama", "ollama", "Ollama", false, "http://127.0.0.1:11434")));
            Assert.That(factory.Create(new IntelligenceConnection { ModelId = "m" }, Providers.IntelligenceKeySourceFixed.NONE), Is.InstanceOf<IIntelligenceStreamingProvider>().And.InstanceOf<IIntelligenceModelCatalog>());
        }

        #endregion

        #region Tools

        private static IntelligenceCapability? Missing(OllamaServerFixture server, IntelligenceConversationRequest request)
        {
            return Assert.ThrowsAsync<IntelligenceCapabilityException>(async () => await server.Provider().ConverseAsync(request))!.Capability;
        }

        #endregion
    }
}
