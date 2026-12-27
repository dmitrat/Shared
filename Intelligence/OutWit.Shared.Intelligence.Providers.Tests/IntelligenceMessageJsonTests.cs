using System.Text.Json.Nodes;
using OutWit.Shared.Intelligence.Providers.Interfaces;
using OutWit.Shared.Intelligence.Providers.Model;
using OutWit.Shared.Intelligence.Providers.Utils;

namespace OutWit.Shared.Intelligence.Providers.Tests
{
    /// <summary>
    /// A conversation a host keeps: what is written comes back equal; what a later version wrote is kept and named, not
    /// lost and not fatal; and a text of the first format, held here letter for letter, is read by every version after it.
    /// </summary>
    [TestFixture]
    public sealed class IntelligenceMessageJsonTests
    {
        #region Constants

        // What customers' databases hold: this text never changes.
        private const string FIRST_FORMAT = """
            {"format":1,"messages":[
            {"id":"m1","role":"user","parts":[{"type":"text","text":"Is this fine?"},{"type":"text","text":"page: runs","isContext":true,"contextMark":"{\"page\":\"0A\"}"},{"type":"image","mediaType":"image/png","data":"AQID","description":"A page"}]},
            {"id":"m2","role":"assistant","parts":[{"type":"text","text":"Let me look."},{"type":"toolCall","callId":"c1","name":"measure","arguments":"{\"lead\": 2}"}],"continuation":"[{\"at\":0}]","continuationProvider":"anthropic"},
            {"id":"m3","role":"tool","parts":[{"type":"toolResult","callId":"c1","isError":true,"content":[{"type":"text","text":"no lead 2"}]}]},
            {"id":"m4","role":"assistant","parts":[{"type":"text","text":"Yes."}],"isWithdrawn":true},
            {"id":"m5","role":"user","parts":[{"type":"text","text":"The application says this:\n","isContext":true},{"type":"text","text":"Finished."}],"isFromHost":true},
            {"id":"m6","role":"user","parts":[{"type":"text","text":"Summed up: all is well.","isContext":true}],"continuation":"[{\"at\":0}]","continuationProvider":"anthropic","summaryTo":"m4"}]}
            """;

        #endregion

        #region Round Trip Tests

        [Test]
        public void WhatIsWrittenComesBackEqualTest()
        {
            var messages = Conversation();

            var read = IntelligenceMessageJson.Read(IntelligenceMessageJson.Write(messages));

            Assert.That(read, Has.Count.EqualTo(messages.Count));
            Assert.That(read.Zip(messages).All(pair => pair.First.Is(pair.Second)), Is.True);
            Assert.That(read[1].Continuation, Is.EqualTo(messages[1].Continuation), "character for character");
        }

        [Test]
        public void TheFirstFormatIsReadForeverTest()
        {
            var read = IntelligenceMessageJson.Read(FIRST_FORMAT);

            Assert.Multiple(() =>
            {
                Assert.That(read.Select(message => (message.Id, message.Role)), Is.EqualTo(new[]
                {
                    ("m1", IntelligenceRole.User), ("m2", IntelligenceRole.Assistant), ("m3", IntelligenceRole.Tool), ("m4", IntelligenceRole.Assistant), ("m5", IntelligenceRole.User),
                    ("m6", IntelligenceRole.User)
                }));
                Assert.That(read[0].Words, Is.EqualTo("Is this fine?"));
                Assert.That(((IntelligenceTextPart)read[0].Parts[1]).ContextMark, Is.EqualTo("""{"page":"0A"}"""));
                Assert.That(((IntelligenceImagePart)read[0].Parts[2]).Data, Is.EqualTo(new byte[] { 1, 2, 3 }));
                Assert.That(read[1].ToolCalls[0].Arguments, Is.EqualTo("""{"lead": 2}"""));
                Assert.That((read[1].Continuation, read[1].ContinuationProvider), Is.EqualTo(("""[{"at":0}]""", "anthropic")));
                Assert.That(((IntelligenceToolResultPart)read[2].Parts[0]).IsError, Is.True);
                Assert.That((read[3].IsWithdrawn, read[3].Words, read[3].Text), Is.EqualTo((true, "", "Yes.")));
                Assert.That((read[5].SummaryTo, read[5].Words, read[4].SummaryTo), Is.EqualTo(("m4", "", (string?)null)));
                Assert.That(((IntelligenceImagePart)read[0].Parts[2]).Description, Is.EqualTo("A page"));
                Assert.That((read[4].IsFromHost, read[4].Words, read[0].IsFromHost), Is.EqualTo((true, "Finished.", false)));
                Assert.That(JsonNode.DeepEquals(JsonNode.Parse(IntelligenceMessageJson.Write(read)), JsonNode.Parse(FIRST_FORMAT)), Is.True,
                    "and what is written now says the same");
            });
        }

        [Test]
        public void AnEmptyHistoryIsAHistoryTest()
        {
            Assert.That(IntelligenceMessageJson.Read(IntelligenceMessageJson.Write([])), Is.Empty);
        }

        #endregion

        #region Later Version Tests

        [Test]
        public void APartALaterVersionWroteIsKeptAsItIsTest()
        {
            const string later = """{"type":"audio","seconds":12.50,"data":"AAE="}""";
            var text = """{"format":1,"kind":"chat","messages":[{"id":"m1","role":"user","mood":"calm","parts":[{"type":"text","text":"Listen","colour":"red"},""" + later + "]}]}";

            var read = IntelligenceMessageJson.Read(text);

            var unread = (IntelligenceUnreadPart)read[0].Parts[1];
            Assert.Multiple(() =>
            {
                Assert.That(read[0].Words, Is.EqualTo("Listen"));
                Assert.That((unread.Kind, unread.Json), Is.EqualTo(("audio", later)));
                Assert.That(IntelligenceMessageJson.Write(read), Does.Contain(later), "written back letter for letter");
                Assert.That(read[0].Clone().Is(read[0]), Is.True);
            });
        }

        [Test]
        public void APartThatLacksWhatItNeedsIsUnreadTest()
        {
            var read = IntelligenceMessageJson.Read("""{"format":1,"messages":[{"role":"assistant","parts":[{"type":"toolCall","callId":"c1"},"words",{}]}]}""");

            Assert.That(read[0].Parts.Cast<IntelligenceUnreadPart>().Select(part => part.Kind), Is.EqualTo(new[] { "toolCall", "", "" }));
            Assert.That(read[0].Id, Is.Not.Empty);
        }

        [TestCase("not json", "it is not JSON")]
        [TestCase("[]", "the version of its format")]
        [TestCase("""{"messages":[]}""", "the version of its format")]
        [TestCase("""{"format":0,"messages":[]}""", "the version of its format")]
        [TestCase("""{"format":2,"messages":[]}""", "format 2 by a later version; this one reads up to 1")]
        [TestCase("""{"format":1}""", "it holds no messages")]
        [TestCase("""{"format":1,"messages":[{"role":"user"}]}""", "Message 1 is not a message")]
        [TestCase("""{"format":1,"messages":[{"role":"narrator","parts":[]}]}""", "Message 1 does not say who speaks")]
        public void ATextThatIsNoConversationIsRefusedInWordsTest(string text, string words)
        {
            Assert.That(() => IntelligenceMessageJson.Read(text), Throws.TypeOf<FormatException>().With.Message.Contains(words));
        }

        #endregion

        #region Attachment Tests

        [Test]
        public void ImagesAreKeptApartTest()
        {
            var shelf = new Shelf();
            var messages = Conversation();

            var text = IntelligenceMessageJson.Write(messages, shelf);

            Assert.Multiple(() =>
            {
                Assert.That(shelf.Images, Has.Count.EqualTo(2), "a person's image and a tool's");
                Assert.That(text, Does.Not.Contain(Convert.ToBase64String([1, 2, 3])));
                Assert.That(IntelligenceMessageJson.Read(text, shelf).Zip(messages).All(pair => pair.First.Is(pair.Second)), Is.True);
            });
        }

        [Test]
        public void AnImageNoLongerThereIsUnreadAndKeepsItsKeyTest()
        {
            var shelf = new Shelf();
            var text = IntelligenceMessageJson.Write(Conversation(), shelf);
            shelf.Images.Clear();

            var read = IntelligenceMessageJson.Read(text, shelf);

            Assert.Multiple(() =>
            {
                Assert.That(read[0].Parts[2], Is.InstanceOf<IntelligenceUnreadPart>());
                Assert.That(IntelligenceMessageJson.Write(read, shelf), Is.EqualTo(text), "found again, it is an image again");
                Assert.That(IntelligenceMessageJson.Read(text)[0].Parts[2], Is.InstanceOf<IntelligenceUnreadPart>(), "nor without its shelf");
            });
        }

        #endregion

        #region History Tests

        [Test]
        public void AHistoryIsHeldToTheRulesOfAConversationTest()
        {
            var messages = Conversation();
            var unread = new IntelligenceMessage { Role = IntelligenceRole.User, Parts = [new IntelligenceUnreadPart("audio", "{}")] };

            Assert.Multiple(() =>
            {
                Assert.That(IntelligenceConversationCheck.HistoryProblem([]), Is.Null, "a new conversation");
                Assert.That(IntelligenceConversationCheck.HistoryProblem(messages), Is.Null, "one that ends with the model's answer");
                Assert.That(IntelligenceConversationCheck.HistoryProblem(messages.Take(3).ToList()), Is.Null, "one whose turn ended at its tools");
                Assert.That(IntelligenceConversationCheck.HistoryProblem([unread]), Is.Null, "one with a part not read");
                Assert.That(IntelligenceConversationCheck.HistoryProblem(messages.Take(2).ToList()), Does.Contain("leaves the call 'c1' unanswered"));
                Assert.That(IntelligenceConversationCheck.HistoryProblem(messages.Skip(1).ToList()), Does.Contain("begins with a person's message"));
                Assert.That(IntelligenceConversationCheck.Problem(new IntelligenceConversationRequest { Messages = [unread], MaximumOutputTokens = 1 }, 10), Does.Contain("holds what only"),
                    "a request holds no part a provider cannot send");
            });
        }

        #endregion

        #region Tools

        private static List<IntelligenceMessage> Conversation()
        {
            return
            [
                new IntelligenceMessage
                {
                    Role = IntelligenceRole.User,
                    Parts = [new IntelligenceTextPart("Это \"норма\"?\n😀"), new IntelligenceTextPart("page: runs") { IsContext = true, ContextMark = "{}" }, new IntelligenceImagePart("image/png", [1, 2, 3])]
                },
                new IntelligenceMessage
                {
                    Role = IntelligenceRole.Assistant, Parts = [new IntelligenceToolCallPart("c1", "measure", """{ "lead": 2 }""")],
                    Continuation = """[{"at":0,"block":{"type":"thinking","thinking":"","signature":"Ab+/=\u0416 <é>"}}]""", ContinuationProvider = "anthropic"
                },
                IntelligenceMessage.Tools(new IntelligenceToolResultPart("c1", [new IntelligenceTextPart("QT 402"), new IntelligenceImagePart("image/png", [4, 5]) { Description = "Sales by month" }], isError: true)),
                new IntelligenceMessage { Role = IntelligenceRole.Assistant, Parts = [new IntelligenceTextPart("Yes.")], IsWithdrawn = true }
            ];
        }

        private sealed class Shelf : IIntelligenceAttachments
        {
            public string Keep(string mediaType, byte[] data)
            {
                var key = Convert.ToHexString(data);
                Images[key] = data;
                return key;
            }

            public byte[]? Find(string key) => Images.GetValueOrDefault(key);

            public Dictionary<string, byte[]> Images { get; } = [];
        }

        #endregion
    }
}
