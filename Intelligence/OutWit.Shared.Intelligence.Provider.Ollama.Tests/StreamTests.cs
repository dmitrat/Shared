using System.Net;
using OutWit.Shared.Intelligence.Provider.Ollama.Tests.Fixtures;
using OutWit.Shared.Intelligence.Providers.Exceptions;
using OutWit.Shared.Intelligence.Providers.Model;

namespace OutWit.Shared.Intelligence.Provider.Ollama.Tests
{
    /// <summary>
    /// A streamed answer, and a model that is loaded first: said so, and waited for.
    /// </summary>
    [TestFixture]
    public sealed class StreamTests
    {
        #region Constants

        private const string STREAM = """
            {"model":"gemma4:12b","message":{"role":"assistant","content":"","thinking":"Let"},"done":false}
            {"model":"gemma4:12b","message":{"role":"assistant","content":"","thinking":" me see."},"done":false}
            {"model":"gemma4:12b","message":{"role":"assistant","content":"I "},"done":false}

            {"model":"gemma4:12b","message":{"role":"assistant","content":"look."},"done":false}
            {"model":"gemma4:12b","message":{"role":"assistant","content":"","tool_calls":[{"id":"a","function":{"index":0,"name":"weather","arguments":{"city":"Haifa"}}}]},"done":false}
            {"model":"gemma4:12b","message":{"role":"assistant","content":""},"done":true,"done_reason":"stop","prompt_eval_count":42,"prompt_eval_cached_count":30,"eval_count":17}
            """;

        #endregion

        #region Stream Tests

        [Test]
        public async Task AnAnswerIsToldAsItComesTest()
        {
            var events = await ReadAsync(new OllamaServerFixture().Then(STREAM).Provider());

            var response = events[^1].Response!;
            Assert.Multiple(() =>
            {
                Assert.That(events.Select(item => item.Kind), Is.EqualTo(new[]
                {
                    IntelligenceStreamEventKind.Started, IntelligenceStreamEventKind.TextDelta, IntelligenceStreamEventKind.TextDelta, IntelligenceStreamEventKind.ToolCallStarted,
                    IntelligenceStreamEventKind.ToolArgumentsDelta, IntelligenceStreamEventKind.ToolCallCompleted, IntelligenceStreamEventKind.UsageUpdated, IntelligenceStreamEventKind.Completed
                }), "the thinking is the model's own and is told no one");
                Assert.That((response.Stop, response.Message.Text, response.Message.Continuation), Is.EqualTo((IntelligenceConversationStopKind.ToolCalls, "I look.", "Let me see.")));
                Assert.That(response.Message.ToolCalls.Single().Arguments, Is.EqualTo("""{"city":"Haifa"}"""));
                Assert.That(response.Usage!.CachedInputTokens, Is.EqualTo(30));
            });
        }

        [TestCase("""{"message":{"content":"It is"},"done":false}""", IntelligenceTransportErrorCode.Network)]
        [TestCase("{\"message\":{\"content\":\"It is\"},\"done\":false}\n{\"error\":\"an error was encountered while running the model\"}", IntelligenceTransportErrorCode.Unavailable)]
        [TestCase("{\"message\":{\"content\":\"It is\"},\"done\":false}\n<html>", null)]
        public async Task AStreamThatBreaksOffFailsTest(string stream, IntelligenceTransportErrorCode? expected)
        {
            var events = await ReadAsync(new OllamaServerFixture().Then(stream).Provider());

            Assert.That((events[^1].Kind, events[^1].Error), Is.EqualTo((IntelligenceStreamEventKind.Failed, expected)));
            Assert.That(events.Count(item => item.Kind is IntelligenceStreamEventKind.Failed or IntelligenceStreamEventKind.Completed), Is.EqualTo(1));
        }

        #endregion

        #region Loading Tests

        [TestCase("""{"models":[]}""", null, true)]
        [TestCase("""{"models":[{"name":"qwen3:4b"}]}""", null, true)]
        [TestCase("""{"models":[{"name":"gemma4:12b","context_length":4096}]}""", null, false)]
        [TestCase("""{"models":[{"name":"gemma4:12b","context_length":4096}]}""", 4096, false)]
        [TestCase("""{"models":[{"name":"gemma4:12b","context_length":4096}]}""", 32768, true)]
        [TestCase("not said", null, false)]
        public async Task AModelThatIsLoadedFirstIsSaidToBeTest(string loaded, int? context, bool isLoading)
        {
            var server = new OllamaServerFixture { Loaded = (HttpStatusCode.OK, loaded) }.Then(STREAM);

            var events = await ReadAsync(server.Provider(new IntelligenceConnection { ModelId = "gemma4:12b", ContextTokens = context }));

            Assert.That(events[0].Kind == IntelligenceStreamEventKind.ModelLoading, Is.EqualTo(isLoading));
            Assert.That(events.Count(item => item.Kind == IntelligenceStreamEventKind.ModelLoading), Is.LessThanOrEqualTo(1));
            Assert.That(events[^1].Kind, Is.EqualTo(IntelligenceStreamEventKind.Completed));
        }

        [Test]
        public async Task AModelThatLoadsIsWaitedForTest()
        {
            var connection = new IntelligenceConnection { ModelId = "gemma4:12b", MaximumRetries = 0, RequestTimeout = TimeSpan.FromMilliseconds(100) };
            var loads = new OllamaServerFixture { Loaded = (HttpStatusCode.OK, """{"models":[]}"""), Thinks = TimeSpan.FromMilliseconds(400) }.Then(STREAM);
            var isLoaded = new OllamaServerFixture { Thinks = TimeSpan.FromMilliseconds(400) }.Then(STREAM);

            Assert.That((await ReadAsync(loads.Provider(connection)))[^1].Kind, Is.EqualTo(IntelligenceStreamEventKind.Completed));
            Assert.That(async () => await ReadAsync(isLoaded.Provider(connection)),
                Throws.TypeOf<IntelligenceTransportException>().With.Property("Code").EqualTo(IntelligenceTransportErrorCode.Timeout));
        }

        #endregion

        #region Tools

        private static async Task<List<IntelligenceStreamEvent>> ReadAsync(IntelligenceProviderOllama provider)
        {
            var events = new List<IntelligenceStreamEvent>();
            await foreach (var item in provider.StreamAsync(ConversationTests.Turn()))
                events.Add(item);

            return events;
        }

        #endregion
    }
}
