using System.Text.Json;
using OutWit.Shared.Intelligence.Provider.Anthropic.Tests.Fixtures;
using OutWit.Shared.Intelligence.Providers.Model;
using OutWit.Shared.Intelligence.Providers.Utils;

namespace OutWit.Shared.Intelligence.Provider.Anthropic.Tests
{
    /// <summary>
    /// What a conversation asks Claude to keep for its next request: the tools with the instructions, and the messages so
    /// far, marked where the next request looks for them; and nothing when the connection says so. And a conversation that
    /// was kept by the host and read again goes as the one that was not.
    /// </summary>
    [TestFixture]
    public sealed class PromptCacheTests
    {
        #region Constants

        private const string ANSWER = """
            {"model":"claude-opus-5-6","stop_reason":"end_turn","content":[{"type":"text","text":"Fine."}],"usage":{"input_tokens":12,"output_tokens":17,"cache_read_input_tokens":900,"cache_creation_input_tokens":88}}
            """;

        #endregion

        #region Mark Tests

        [Test]
        public async Task TheInstructionsAndTheConversationsEndAreMarkedTest()
        {
            var sent = await SendAsync(Conversation(3), true);

            Assert.Multiple(() =>
            {
                Assert.That(Marked(sent.GetProperty("system")[0]), Is.True, "the tools come before the instructions and are kept with them");
                Assert.That(sent.GetProperty("system")[0].GetProperty("text").GetString(), Is.EqualTo("You answer about the weather."));
                Assert.That(sent.GetProperty("system")[0].GetProperty("type").GetString(), Is.EqualTo("text"));
                Assert.That(sent.GetProperty("tools").EnumerateArray().Any(Marked), Is.False);
                Assert.That(Marks(sent), Is.EqualTo(new[] { (0, 1), (2, 0) }), "the last block of the last turn, and of the turn the last request ended with");
            });
        }

        [Test]
        public async Task TheLastRequestsMarkIsStillThereInTheNextTest()
        {
            var before = Marks(await SendAsync(Conversation(3), true));
            var now = Marks(await SendAsync(Conversation(5), true));

            Assert.That(now, Does.Contain(before[^1]), "what the last request wrote is where this one reads");
            Assert.That(now, Has.Length.EqualTo(2), "of the four marks a request may have, three");
        }

        [Test]
        public async Task ToolsWithoutInstructionsAreMarkedThemselvesTest()
        {
            var request = Conversation(1);
            request.Instructions = string.Empty;

            var sent = await SendAsync(request, true);

            Assert.That(Marked(sent.GetProperty("tools")[0]), Is.True);
            Assert.That(sent.TryGetProperty("system", out _), Is.False);
        }

        [Test]
        public async Task AConnectionMayAskForNothingToBeKeptTest()
        {
            var sent = await SendAsync(Conversation(3), false);

            Assert.That(sent.GetRawText(), Does.Not.Contain("cache_control"));
            Assert.That(sent.GetProperty("system").GetString(), Is.EqualTo("You answer about the weather."));
        }

        [Test]
        public async Task WhatWasReadFromTheCacheAndWrittenToItIsCountedTest()
        {
            var response = await Provider(new HttpMessageHandlerFixture { RawResponse = ANSWER }, true).ConverseAsync(Conversation(1));

            Assert.That((response.Usage!.InputTokens, response.Usage.CachedInputTokens, response.Usage.CacheWriteInputTokens), Is.EqualTo(((int?)1000, (int?)900, (int?)88)));
        }

        #endregion

        #region Kept Tests

        [Test]
        public async Task AConversationReadAgainGoesAsItWentTest()
        {
            var request = Conversation(5);
            var before = await SendAsync(request, true);

            request.Messages = IntelligenceMessageJson.Read(IntelligenceMessageJson.Write(request.Messages));
            var now = await SendAsync(request, true);

            Assert.That(now.GetRawText(), Is.EqualTo(before.GetRawText()));
            Assert.That(now.GetRawText(), Does.Contain("sig-1").And.Contain("sig-2"));
        }

        [Test]
        public async Task ThinkingOfAnotherProviderIsNotSentTest()
        {
            var request = Conversation(5);
            request.Messages[1].Continuation = "what another provider needs, in its own words";
            request.Messages[1].ContinuationProvider = "another";

            var sent = await SendAsync(request, true);

            Assert.That(sent.GetProperty("messages")[1].GetRawText(), Does.Not.Contain("another").And.Contains("toolu_1"), "the words and the calls go, what only the other reads does not");
            Assert.That(sent.GetRawText(), Does.Contain("sig-2"), "its own goes");
        }

        #endregion

        #region Tools

        private static async Task<JsonElement> SendAsync(IntelligenceConversationRequest request, bool isCached)
        {
            var handler = new HttpMessageHandlerFixture { RawResponse = ANSWER };
            await Provider(handler, isCached).ConverseAsync(request);
            return JsonDocument.Parse(handler.RequestJson).RootElement;
        }

        private static IntelligenceProviderAnthropic Provider(HttpMessageHandlerFixture handler, bool isCached)
        {
            return new IntelligenceProviderAnthropic(new IntelligenceConnection { ModelId = "claude-opus-5-6", MaximumRetries = 0, IsPromptCached = isCached },
                new KeySourceFixture("test-key-not-real"), new HttpClient(handler));
        }

        private static IntelligenceConversationRequest Conversation(int messages)
        {
            IntelligenceMessage[] all =
            [
                new IntelligenceMessage { Role = IntelligenceRole.User, Parts = [new IntelligenceTextPart("Weather?"), new IntelligenceTextPart("[page r1] runs") { IsContext = true }] },
                Thinking("sig-1", new IntelligenceToolCallPart("toolu_1", "weather", """{"city":"Haifa"}""")),
                IntelligenceMessage.Tools(new IntelligenceToolResultPart("toolu_1", "21 °C")),
                Thinking("sig-2", new IntelligenceTextPart("It is 21 °C.")),
                IntelligenceMessage.User("And tomorrow?")
            ];
            return new IntelligenceConversationRequest
            {
                Label = "chat", Instructions = "You answer about the weather.", MaximumOutputTokens = 1000, Messages = all.Take(messages).ToList(),
                Tools = [new IntelligenceToolDeclaration { Name = "weather", Description = "The weather in a city.", InputSchema = """{"type":"object"}""" }]
            };
        }

        private static IntelligenceMessage Thinking(string signature, IntelligencePart part)
        {
            return new IntelligenceMessage
            {
                Role = IntelligenceRole.Assistant, Parts = [part], ContinuationProvider = "anthropic",
                Continuation = $$$"""[{"at":0,"block":{"type":"thinking","thinking":"","signature":"{{{signature}}}"}}]"""
            };
        }

        private static bool Marked(JsonElement block)
        {
            return block.TryGetProperty("cache_control", out var mark) && mark.GetProperty("type").GetString() == "ephemeral";
        }

        // Where the messages are marked: the message and the block in it.
        private static (int Message, int Block)[] Marks(JsonElement request)
        {
            return request.GetProperty("messages").EnumerateArray()
                .SelectMany((message, at) => message.GetProperty("content").EnumerateArray().Select((block, place) => (At: (at, place), IsMarked: Marked(block))))
                .Where(item => item.IsMarked).Select(item => item.At).ToArray();
        }

        #endregion
    }
}
