using System.Text.Json;
using OutWit.Shared.Intelligence.Provider.Anthropic.Tests.Fixtures;
using OutWit.Shared.Intelligence.Providers.Model;

namespace OutWit.Shared.Intelligence.Provider.Anthropic.Tests
{
    /// <summary>
    /// The application's own words in a conversation with Claude: a message of their own where the model and the place take
    /// one, right after a person's turn that says whose they are; beside the tools' answers and for the models that take
    /// none, text in the person's turn.
    /// </summary>
    [TestFixture]
    public sealed class HostMessageTests
    {
        #region Constants

        private const string ANSWER = """
            {"model":"claude-opus-5-6","stop_reason":"end_turn","content":[{"type":"text","text":"Fine."}],"usage":{"input_tokens":12,"output_tokens":17}}
            """;

        private const string WHOSE = "The application says this, not the person:\n";

        private const string WORDS = "The analysis is finished.";

        #endregion

        #region Tests

        [TestCase("claude-opus-5-6")]
        [TestCase("claude-sonnet-5-6")]
        [TestCase("claude-haiku-5-5-20260915")]
        public async Task TheApplicationsWordsStandInTheirOwnMessageTest(string model)
        {
            var sent = await SendAsync(model, IntelligenceMessage.User("Analyse it."), Says("I wait."), Host());

            Assert.That(Turns(sent), Is.EqualTo(new[] { ("user", "Analyse it."), ("assistant", "I wait."), ("user", WHOSE), ("system", WORDS) }));
        }

        [Test]
        public async Task TheyStayThereInTheNextRequestTest()
        {
            var before = await SendAsync("claude-opus-5-6", IntelligenceMessage.User("Analyse it."), Says("I wait."), Host());
            var now = await SendAsync("claude-opus-5-6", IntelligenceMessage.User("Analyse it."), Says("I wait."), Host(), Says("Three events."), IntelligenceMessage.User("Which?"));

            Assert.That(Turns(now).Take(4), Is.EqualTo(Turns(before)), "what was sent is what the thinking after it is held to");
            Assert.That(Turns(now).Skip(4), Is.EqualTo(new[] { ("assistant", "Three events."), ("user", "Which?") }));
        }

        [TestCase("claude-sonnet-5")]
        [TestCase("claude-sonnet-4-6")]
        public async Task AModelThatTakesNoneReadsThemAsMarkedTextTest(string model)
        {
            var sent = await SendAsync(model, IntelligenceMessage.User("Analyse it."), Says("I wait."), Host());

            Assert.That(Turns(sent)[^1], Is.EqualTo(("user", WHOSE + WORDS)));
        }

        [Test]
        public async Task AfterTheToolsAnswersTheyGoBesideThemTest()
        {
            var sent = await SendAsync("claude-opus-5-6", IntelligenceMessage.User("Analyse it."),
                new IntelligenceMessage { Role = IntelligenceRole.Assistant, Parts = [new IntelligenceToolCallPart("toolu_1", "weather", "{}")] },
                IntelligenceMessage.Tools(new IntelligenceToolResultPart("toolu_1", "21")), Host());

            var last = sent.GetProperty("messages").EnumerateArray().Last();
            Assert.That(last.GetProperty("role").GetString(), Is.EqualTo("user"));
            Assert.That(last.GetProperty("content").EnumerateArray().Select(block => block.GetProperty("type").GetString()), Is.EqualTo(new[] { "tool_result", "text", "text" }));
        }

        [Test]
        public async Task BeforeAPersonsWordsTheyGoBesideThemTest()
        {
            var sent = await SendAsync("claude-opus-5-6", IntelligenceMessage.User("Analyse it."), Says("I wait."), Host(), IntelligenceMessage.User("Well?"));

            Assert.That(Turns(sent).Select(turn => turn.Role), Is.EqualTo(new[] { "user", "assistant", "user" }), "the service takes the application's message only before the model's");
        }

        #endregion

        #region Tools

        private static async Task<JsonElement> SendAsync(string model, params IntelligenceMessage[] messages)
        {
            var handler = new HttpMessageHandlerFixture { RawResponse = ANSWER };
            var provider = new IntelligenceProviderAnthropic(new IntelligenceConnection { ModelId = model, MaximumRetries = 0 }, new KeySourceFixture("test-key-not-real"), new HttpClient(handler));
            await provider.ConverseAsync(new IntelligenceConversationRequest
            {
                Label = "chat", Instructions = "You analyse records.", MaximumOutputTokens = 1000, Messages = messages,
                Tools = [new IntelligenceToolDeclaration { Name = "weather", Description = "The weather.", InputSchema = """{"type":"object"}""" }]
            });
            return JsonDocument.Parse(handler.RequestJson).RootElement;
        }

        private static IntelligenceMessage Host()
        {
            return new IntelligenceMessage
            {
                Role = IntelligenceRole.User, IsFromHost = true, Parts = [new IntelligenceTextPart(WHOSE) { IsContext = true }, new IntelligenceTextPart(WORDS)]
            };
        }

        private static IntelligenceMessage Says(string text)
        {
            return new IntelligenceMessage { Role = IntelligenceRole.Assistant, Parts = [new IntelligenceTextPart(text)] };
        }

        private static (string Role, string Text)[] Turns(JsonElement request)
        {
            return request.GetProperty("messages").EnumerateArray().Select(message => (message.GetProperty("role").GetString()!,
                string.Concat(message.GetProperty("content").EnumerateArray().Select(block => block.TryGetProperty("text", out var text) ? text.GetString() : "")))).ToArray();
        }

        #endregion
    }
}
