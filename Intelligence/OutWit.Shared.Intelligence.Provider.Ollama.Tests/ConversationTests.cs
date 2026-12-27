using System.Net;
using System.Text.Json;
using OutWit.Shared.Intelligence.Provider.Ollama.Tests.Fixtures;
using OutWit.Shared.Intelligence.Providers.Exceptions;
using OutWit.Shared.Intelligence.Providers.Model;

namespace OutWit.Shared.Intelligence.Provider.Ollama.Tests
{
    /// <summary>
    /// A conversation as Ollama's own API has it, and its answer read back.
    /// </summary>
    [TestFixture]
    public sealed class ConversationTests
    {
        #region Constants

        private const string WEATHER = """{"type":"object","properties":{"city":{"type":"string"}}}""";

        #endregion

        #region Request Tests

        [Test]
        public async Task AConversationGoesInTheServersWordsTest()
        {
            var server = new OllamaServerFixture();
            var request = Turn();
            request.Temperature = 0.5;
            request.Seed = 7;
            request.Messages =
            [
                new IntelligenceMessage { Role = IntelligenceRole.User, Parts = [new IntelligenceTextPart("What is it?"), new IntelligenceImagePart("image/png", [1, 2, 3]), new IntelligenceTextPart("page: runs") { IsContext = true }] },
                new IntelligenceMessage { Role = IntelligenceRole.Assistant, Parts = [new IntelligenceTextPart("Let me look."), new IntelligenceToolCallPart("a", "weather", """{"city":"Haifa"}"""), new IntelligenceToolCallPart("b", "sky", "{}")] },
                IntelligenceMessage.Tools(new IntelligenceToolResultPart("a", "21 °C"), new IntelligenceToolResultPart("b", [new IntelligenceTextPart("no camera"), new IntelligenceImagePart("image/png", [4])], isError: true))
            ];

            await server.Provider(new IntelligenceConnection { ModelId = "gemma4:12b", ContextTokens = 32768, KeepLoaded = TimeSpan.FromMinutes(30) }).ConverseAsync(request);

            var sent = server.Chats.Single();
            var messages = sent.GetProperty("messages");
            Assert.Multiple(() =>
            {
                Assert.That(messages.EnumerateArray().Select(message => message.GetProperty("role").GetString()), Is.EqualTo(new[] { "system", "user", "assistant", "tool", "tool" }));
                Assert.That(messages[0].GetProperty("content").GetString(), Is.EqualTo("You answer."));
                Assert.That(messages[1].GetProperty("content").GetString(), Is.EqualTo("What is it?\n\npage: runs"));
                Assert.That(messages[1].GetProperty("images")[0].GetString(), Is.EqualTo("AQID"), "bare base64");
                Assert.That(messages[2].GetProperty("tool_calls")[0].GetRawText(), Is.EqualTo("""{"id":"a","function":{"name":"weather","arguments":{"city":"Haifa"}}}"""), "the arguments as an object");
                Assert.That((messages[3].GetProperty("tool_name").GetString(), messages[3].GetProperty("tool_call_id").GetString(), messages[3].GetProperty("content").GetString()),
                    Is.EqualTo(("weather", "a", "21 °C")));
                Assert.That((messages[4].GetProperty("tool_name").GetString(), messages[4].GetProperty("content").GetString()), Is.EqualTo(("sky", "[error] no camera")));
                Assert.That(messages[4].GetProperty("images").GetArrayLength(), Is.EqualTo(1));
                Assert.That(sent.GetProperty("tools")[0].GetProperty("function").GetProperty("name").GetString(), Is.EqualTo("weather"));
                Assert.That(sent.GetProperty("options").GetRawText(), Is.EqualTo("""{"num_predict":500,"num_ctx":32768,"temperature":0.5,"seed":7}"""));
                Assert.That(sent.GetProperty("keep_alive").GetInt32(), Is.EqualTo(1800));
                Assert.That((sent.GetProperty("truncate").GetBoolean(), sent.GetProperty("shift").GetBoolean()), Is.EqualTo((false, false)), "nothing is cut in silence");
                Assert.That(sent.GetProperty("stream").GetBoolean(), Is.False);
            });
        }

        [Test]
        public async Task WhatAConnectionDoesNotSayIsTheServersTest()
        {
            var server = new OllamaServerFixture();

            await server.Provider().ConverseAsync(Turn());
            await server.Provider(new IntelligenceConnection { ModelId = "gemma4:12b", KeepLoaded = Timeout.InfiniteTimeSpan }).ConverseAsync(Turn());

            Assert.That(server.Chats[0].TryGetProperty("keep_alive", out _), Is.False);
            Assert.That(server.Chats[0].GetProperty("options").TryGetProperty("num_ctx", out _), Is.False);
            Assert.That(server.Chats[0].TryGetProperty("think", out _), Is.False);
            Assert.That(server.Chats[1].GetProperty("keep_alive").GetInt32(), Is.EqualTo(-1));
        }

        [Test]
        public async Task ThinkingIsGivenBackWithinItsTurnTest()
        {
            var server = new OllamaServerFixture();
            var request = Turn();
            request.Messages =
            [
                IntelligenceMessage.User("Weather?"), Thinking("past", "ollama", new IntelligenceTextPart("21 °C.")), IntelligenceMessage.User("And there?"),
                Thinking("now", "ollama", new IntelligenceToolCallPart("a", "weather", "{}")), IntelligenceMessage.Tools(new IntelligenceToolResultPart("a", "19 °C")),
                Thinking("another's", "anthropic", new IntelligenceToolCallPart("b", "weather", "{}")), IntelligenceMessage.Tools(new IntelligenceToolResultPart("b", "18 °C"))
            ];

            await server.Provider().ConverseAsync(request);

            var thoughts = server.Chats.Single().GetProperty("messages").EnumerateArray().Where(message => message.TryGetProperty("thinking", out _)).Select(message => message.GetProperty("thinking").GetString());
            Assert.That(thoughts, Is.EqualTo(new[] { "now" }));
        }

        [TestCase("[false,true]", IntelligenceReasoning.Default, null)]
        [TestCase("[false,true]", IntelligenceReasoning.None, "false")]
        [TestCase("[false,true]", IntelligenceReasoning.High, "true")]
        [TestCase("[true]", IntelligenceReasoning.None, "true")]
        [TestCase("""["low","medium","high"]""", IntelligenceReasoning.None, "\"low\"")]
        [TestCase("""["low","medium","high"]""", IntelligenceReasoning.High, "\"high\"")]
        [TestCase("""["max"]""", IntelligenceReasoning.Low, null)]
        public async Task AModelIsAskedToThinkAsItCanTest(string values, IntelligenceReasoning reasoning, string? expected)
        {
            var server = new OllamaServerFixture { Show = (HttpStatusCode.OK, $$"""{"capabilities":["completion","tools","thinking"],"thinking":{"values":{{values}} } }""") };
            var request = Turn();
            request.Reasoning = reasoning;

            await server.Provider().ConverseAsync(request);

            Assert.That(server.Chats.Single().TryGetProperty("think", out var think) ? think.GetRawText() : null, Is.EqualTo(expected));
        }

        [TestCase("""{"capabilities":["completion","tools"]}""", null)]
        [TestCase("""{"capabilities":["completion","tools","thinking"]}""", "false")]
        [TestCase("{}", null)]
        public async Task AServerThatDoesNotSayHowIsAskedPlainlyTest(string show, string? expected)
        {
            var server = new OllamaServerFixture { Show = (HttpStatusCode.OK, show) };
            var request = Turn();
            request.Reasoning = IntelligenceReasoning.None;

            await server.Provider().ConverseAsync(request);

            Assert.That(server.Chats.Single().TryGetProperty("think", out var think) ? think.GetRawText() : null, Is.EqualTo(expected));
        }

        [Test]
        public async Task AStructuredRequestGoesWithItsSchemaTest()
        {
            var server = new OllamaServerFixture().Then(OllamaServerFixture.Answer("""{"city":"Haifa"}""")).Then(OllamaServerFixture.Answer("", reason: "length", output: 200));
            var request = new IntelligenceRequest { Label = "plan", Instructions = "You extract.", Content = "Weather in Haifa", Schema = WEATHER, MaximumOutputTokens = 200 };

            var answer = await server.Provider().SendAsync(request);
            var cut = await server.Provider().SendAsync(request);

            Assert.Multiple(() =>
            {
                Assert.That(server.Chats[0].GetProperty("format").GetRawText(), Is.EqualTo(WEATHER));
                Assert.That((answer.Text, answer.Stop, answer.InputTokens, answer.OutputTokens, answer.ModelId), Is.EqualTo(("""{"city":"Haifa"}""", IntelligenceStopKind.Complete, 42, 17, "gemma4:12b")));
                Assert.That((cut.Text, cut.Stop), Is.EqualTo(((string?)null, IntelligenceStopKind.OutputLimit)));
            });
        }

        #endregion

        #region Answer Tests

        [Test]
        public async Task AnAnswerIsReadBackTest()
        {
            var calls = """[{"id":"x","function":{"index":0,"name":"weather","arguments":{"city":"Haifa"}}},{"id":"x","function":{"name":"weather","arguments":{"city":"Acre"}}},{"function":{"name":"sky","arguments":{}}}]""";
            var server = new OllamaServerFixture().Then(OllamaServerFixture.Answer("Let me look.", "Hmm.", calls));

            var response = await server.Provider().ConverseAsync(Turn());

            var found = response.Message.ToolCalls;
            Assert.Multiple(() =>
            {
                Assert.That((response.Stop, response.Message.Text, response.ModelId), Is.EqualTo((IntelligenceConversationStopKind.ToolCalls, "Let me look.", "gemma4:12b")));
                Assert.That((response.Message.Continuation, response.Message.ContinuationProvider), Is.EqualTo(("Hmm.", "ollama")));
                Assert.That(found.Select(call => (call.Name, call.Arguments)), Is.EqualTo(new[] { ("weather", """{"city":"Haifa"}"""), ("weather", """{"city":"Acre"}"""), ("sky", "{}") }));
                Assert.That(found.Select(call => call.CallId).Distinct().Count(), Is.EqualTo(3), "two calls never merge");
                Assert.That((response.Usage!.InputTokens, response.Usage.OutputTokens, response.Usage.CachedInputTokens), Is.EqualTo(((int?)42, (int?)17, (int?)30)));
            });
        }

        [TestCase("stop", 17, IntelligenceConversationStopKind.Complete)]
        [TestCase("length", 500, IntelligenceConversationStopKind.OutputLimit)]
        [TestCase("length", 17, IntelligenceConversationStopKind.ContextFull)]
        [TestCase("load", 0, IntelligenceConversationStopKind.Incomplete)]
        public async Task AnAnswerSaysWhyItStoppedTest(string reason, int output, IntelligenceConversationStopKind expected)
        {
            var whole = new OllamaServerFixture().Then(OllamaServerFixture.Answer("It is", reason: reason, output: output));

            Assert.That((await whole.Provider().ConverseAsync(Turn())).Stop, Is.EqualTo(expected));

            var streamed = new List<IntelligenceStreamEvent>();
            await foreach (var item in whole.Provider().StreamAsync(Turn()))
                streamed.Add(item);

            Assert.That(streamed[^1].Response!.Stop, Is.EqualTo(expected));
        }

        [Test]
        public void WhatIsNoAnswerIsUnreadableTest()
        {
            var server = new OllamaServerFixture().Then("<html>");

            Assert.That(async () => await server.Provider().ConverseAsync(Turn()), Throws.TypeOf<IntelligenceEnvelopeException>().With.Property("Label").EqualTo("chat"));
        }

        #endregion

        #region Tools

        internal static IntelligenceConversationRequest Turn()
        {
            return new IntelligenceConversationRequest
            {
                Label = "chat", Instructions = "You answer.", MaximumOutputTokens = 500, Messages = [IntelligenceMessage.User("Weather?")],
                Tools = [new IntelligenceToolDeclaration { Name = "weather", Description = "The weather in a city.", InputSchema = WEATHER }]
            };
        }

        private static IntelligenceMessage Thinking(string thoughts, string provider, IntelligencePart part)
        {
            return new IntelligenceMessage { Role = IntelligenceRole.Assistant, Parts = [part], Continuation = thoughts, ContinuationProvider = provider };
        }

        #endregion
    }
}
