using OutWit.Shared.Intelligence.Providers.Model;
using OutWit.Shared.Intelligence.Providers.Utils;

namespace OutWit.Shared.Intelligence.Providers.Tests
{
    /// <summary>
    /// The conversation contract every provider holds: a history is well formed before it is sent (each tool answer
    /// answers a call of the message before, every call is answered, nobody says what is not theirs to say); a stream's
    /// events come in order and end once, and a call is handed on only whole; the data compares by value and copies deep.
    /// </summary>
    [TestFixture]
    public sealed class IntelligenceConversationTests
    {
        #region Check Tests

        [Test]
        public void AWellFormedConversationHasNoProblemTest()
        {
            Assert.That(IntelligenceConversationCheck.Problem(Turn(IntelligenceMessage.User("Hi"), Calling("c1", "c2"), Answers("c1", "c2"), IntelligenceMessage.User("Thanks")), 1000), Is.Null);
        }

        [TestCase("stranger", "message 3 answers the call 'c9', which the message before it did not make")]
        [TestCase("unanswered", "message 3 leaves the call 'c2' unanswered")]
        [TestCase("twice", "message 3 answers one call twice")]
        [TestCase("skipped", "message 3 comes before the tools answered the calls of the message before it")]
        [TestCase("person-calls", "message 1, a person's, holds what only a model or a tool may say")]
        [TestCase("same-id", "message 4 has a tool call without an id of its own")]
        [TestCase("broken-arguments", "message 2 has a tool call whose arguments are not a JSON object")]
        [TestCase("ends-open", "the conversation leaves the call 'c1' unanswered")]
        [TestCase("model-first", "a conversation begins with a person's message")]
        [TestCase("model-last", "a conversation ends with a person's message or the tools' answers, not the model's")]
        public void AConversationNotWellFormedSaysWhyTest(string shape, string why)
        {
            var messages = shape switch
            {
                "stranger" => new[] { IntelligenceMessage.User("Hi"), Calling("c1"), Answers("c9") },
                "unanswered" => [IntelligenceMessage.User("Hi"), Calling("c1", "c2"), Answers("c1")],
                "twice" => [IntelligenceMessage.User("Hi"), Calling("c1"), Answers("c1", "c1")],
                "skipped" => [IntelligenceMessage.User("Hi"), Calling("c1"), IntelligenceMessage.User("Well?")],
                "person-calls" => [new IntelligenceMessage { Role = IntelligenceRole.User, Parts = [new IntelligenceToolCallPart("c1", "weather", "{}")] }],
                "same-id" => [IntelligenceMessage.User("Hi"), Calling("c1"), Answers("c1"), Calling("c1"), Answers("c1")],
                "ends-open" => [IntelligenceMessage.User("Hi"), Calling("c1")],
                "model-first" => [Saying("Hello."), IntelligenceMessage.User("Hi")],
                "model-last" => [IntelligenceMessage.User("Hi"), Saying("Hello.")],
                _ => [IntelligenceMessage.User("Hi"), new IntelligenceMessage { Role = IntelligenceRole.Assistant, Parts = [new IntelligenceToolCallPart("c1", "weather", "{\"city\":")] }]
            };

            Assert.That(IntelligenceConversationCheck.Problem(Turn(messages), 1000), Is.EqualTo(why));
        }

        [Test]
        public void ASummaryIsAskedOfAConversationThatMayEndWithTheModelTest()
        {
            var request = Turn(IntelligenceMessage.User("Hi"), Saying("Hello."));
            request.IsCompaction = true;
            var open = Turn(IntelligenceMessage.User("Hi"), Calling("c1"));
            open.IsCompaction = true;
            var forced = request.Clone();
            forced.ToolChoice = IntelligenceToolChoice.REQUIRED;
            var held = request.Clone();
            held.AnswerSchema = """{"type":"object"}""";
            var said = Turn(IntelligenceMessage.User("Hi"), Saying("Hello."), IntelligenceMessage.User("Well?"));
            said.Messages[1].SummaryTo = "m1";

            Assert.Multiple(() =>
            {
                Assert.That(IntelligenceConversationCheck.Problem(request, 1000), Is.Null);
                Assert.That(IntelligenceConversationCheck.Problem(open, 1000), Is.EqualTo("the conversation leaves the call 'c1' unanswered"));
                Assert.That(IntelligenceConversationCheck.Problem(forced, 1000), Does.StartWith("a summary is asked for with a schema of the answer"));
                Assert.That(IntelligenceConversationCheck.Problem(held, 1000), Does.StartWith("a summary is asked for with a schema of the answer"));
                Assert.That(IntelligenceConversationCheck.Problem(said, 1000), Is.EqualTo("message 2 is a summary, and stands in the person's place"));
            });
        }

        [Test]
        public void ToolsAndTheChoiceOfThemAreHeldToWhatIsDeclaredTest()
        {
            var twice = Turn(IntelligenceMessage.User("Hi"));
            twice.Tools = [Weather(), Weather()];
            var stranger = Turn(IntelligenceMessage.User("Hi"));
            stranger.ToolChoice = IntelligenceToolChoice.Specific("calendar");
            var none = Turn(IntelligenceMessage.User("Hi"));
            none.Tools = [];
            none.ToolChoice = IntelligenceToolChoice.REQUIRED;
            var dotted = Turn(IntelligenceMessage.User("Hi"));
            dotted.Tools = [new IntelligenceToolDeclaration { Name = "github.create_issue", InputSchema = """{"type":"object"}""" }];
            var schema = Turn(IntelligenceMessage.User("Hi"));
            schema.Tools = [];
            schema.AnswerSchema = "[1]";

            Assert.Multiple(() =>
            {
                Assert.That(IntelligenceConversationCheck.Problem(twice, 1000), Is.EqualTo("the tool 'weather' is declared twice"));
                Assert.That(IntelligenceConversationCheck.Problem(stranger, 1000), Is.EqualTo("the tool chosen, 'calendar', is not declared"));
                Assert.That(IntelligenceConversationCheck.Problem(none, 1000), Is.EqualTo("a tool is required, and none is declared"));
                Assert.That(IntelligenceConversationCheck.Problem(Turn(IntelligenceMessage.User("Hi")), 10), Is.EqualTo("the output limit must be between 1 and 10"));
                Assert.That(IntelligenceConversationCheck.Problem(Turn(), 1000), Is.EqualTo("a conversation has at least one message"));
                Assert.That(IntelligenceConversationCheck.Problem(dotted, 1000), Does.StartWith("the tool 'github.create_issue' has a name vendors refuse"));
                Assert.That(IntelligenceConversationCheck.Problem(schema, 1000), Is.EqualTo("the answer's schema is not a JSON object"));
            });
        }

        #endregion

        #region Stream Tests

        [Test]
        public void AStreamsEventsComeInOrderAndItsCallsWholeTest()
        {
            var assembler = new IntelligenceStreamAssembler("r1");
            var events = new List<IntelligenceStreamEvent?>
            {
                assembler.Started(), assembler.Text("Let me "), assembler.Text("look."), assembler.CallStarted("a", "weather"),
                assembler.Arguments("a", "{\"city\""), assembler.Arguments("a", ":\"Haifa\"}"), assembler.CallStarted("b", "weather"), assembler.Arguments("b", "{\"ci")
            };
            events.AddRange(assembler.EndCalls());
            events.Add(assembler.Completed(IntelligenceConversationStopKind.ToolCalls, "m1"));
            var told = events.OfType<IntelligenceStreamEvent>().ToList();
            var response = told[^1].Response!;

            Assert.Multiple(() =>
            {
                Assert.That(told.Select(item => item.Sequence), Is.EqualTo(Enumerable.Range(0, told.Count).Select(index => (long)index)));
                Assert.That(told.Count(item => item.Kind == IntelligenceStreamEventKind.ToolCallCompleted), Is.EqualTo(1), "only the whole call completes");
                Assert.That(response.Message.ToolCalls.Single().CallId, Is.EqualTo("a"));
                Assert.That(response.Stop, Is.EqualTo(IntelligenceConversationStopKind.Incomplete), "a call cut off leaves the answer incomplete");
                Assert.That(response.Message.Text, Is.EqualTo("Let me look."));
                Assert.That(told.All(item => item.RequestId == "r1"), Is.True);
            });
        }

        [Test]
        public void TextOnEitherSideOfABreakIsTwoPartsTest()
        {
            var assembler = new IntelligenceStreamAssembler("r1");
            assembler.Text("Before.");
            var at = assembler.Break();
            assembler.Text("After.");

            var response = assembler.Completed(IntelligenceConversationStopKind.Complete, "m1").Response!;

            Assert.That(at, Is.EqualTo(1));
            Assert.That(response.Message.Parts.OfType<IntelligenceTextPart>().Select(part => part.Text), Is.EqualTo(new[] { "Before.", "After." }));
        }

        [Test]
        public void ACallEndedByTheAnswersEndTellsNoEventOfItsOwnTest()
        {
            var assembler = new IntelligenceStreamAssembler("r1");
            var told = new List<IntelligenceStreamEvent?> { assembler.Started(), assembler.CallStarted("a", "weather"), assembler.Arguments("a", "{}") };
            told.Add(assembler.Completed(IntelligenceConversationStopKind.ToolCalls, "m1"));

            Assert.That(told.Select(item => item!.Sequence), Is.EqualTo(new long[] { 0, 1, 2, 3 }), "no number is skipped");
            Assert.That(told[^1]!.Response!.Message.ToolCalls.Single().CallId, Is.EqualTo("a"));
        }

        [Test]
        public void AStreamEndsOnceTest()
        {
            var assembler = new IntelligenceStreamAssembler("r1");
            assembler.Failed(IntelligenceTransportErrorCode.Network);

            Assert.That(() => assembler.Completed(IntelligenceConversationStopKind.Complete, "m1"), Throws.InvalidOperationException);
            Assert.That(assembler.IsEnded, Is.True);
        }

        [Test]
        public void ACountNotGivenStaysAsItWasTest()
        {
            var assembler = new IntelligenceStreamAssembler("r1");
            assembler.Usage(new IntelligenceUsage { InputTokens = 30, CacheWriteInputTokens = 20 });
            var second = assembler.Usage(new IntelligenceUsage { OutputTokens = 12 });

            Assert.That((second.Usage!.InputTokens, second.Usage.CacheWriteInputTokens, second.Usage.OutputTokens, second.Usage.ReasoningTokens), Is.EqualTo(((int?)30, (int?)20, (int?)12, (int?)null)));
            Assert.That(second.Usage.Is(new IntelligenceUsage { InputTokens = 30, OutputTokens = 12 }), Is.False, "what was written to the cache is a count of its own");
        }

        [Test]
        public void ACallTheServiceCutOffIsLeftOutHoweverWholeItLooksTest()
        {
            var assembler = new IntelligenceStreamAssembler("r1");
            assembler.CallStarted("whole", "weather");
            assembler.CallEnded("whole");
            assembler.CallStarted("cut", "weather");

            assembler.CallBroken("whole");
            assembler.CallBroken("cut");
            assembler.CallBroken("nobody's");

            Assert.That(assembler.EndCalls(), Is.Empty);
            var response = assembler.Completed(IntelligenceConversationStopKind.OutputLimit, "m1").Response!;
            Assert.That((response.Message.ToolCalls.Single().CallId, response.Stop), Is.EqualTo(("whole", IntelligenceConversationStopKind.Incomplete)));
        }

        #endregion

        #region Model Tests

        [Test]
        public void TheConversationsDataComparesByValueAndCopiesDeepTest()
        {
            var request = Turn(IntelligenceMessage.User("Hi"), Calling("c1"), Answers("c1"),
                new IntelligenceMessage { Role = IntelligenceRole.User, Parts = [new IntelligenceImagePart("image/png", [1, 2]) { Description = "A page" }] });
            var copy = request.Clone();

            Assert.Multiple(() =>
            {
                Assert.That(copy.Is(request), Is.True);
                Assert.That(copy.Messages[0], Is.Not.SameAs(request.Messages[0]));
                ((IntelligenceImagePart)copy.Messages[3].Parts[0]).Data[0] = 9;
                Assert.That(((IntelligenceImagePart)request.Messages[3].Parts[0]).Data[0], Is.EqualTo(1), "an image's bytes are its own");
                Assert.That(((IntelligenceImagePart)copy.Messages[3].Parts[0]).Description, Is.EqualTo("A page"));
                Assert.That(copy.Is(request), Is.False);
            });
        }

        [Test]
        public void TheStateBesideAPersonsWordsIsNotTheirWordsTest()
        {
            var message = new IntelligenceMessage
            {
                Role = IntelligenceRole.User, Parts = [new IntelligenceTextPart("Where am I?"), new IntelligenceTextPart("route: runs") { IsContext = true }]
            };

            Assert.Multiple(() =>
            {
                Assert.That(message.Words, Is.EqualTo("Where am I?"));
                Assert.That(message.Text, Is.EqualTo("Where am I?route: runs"), "the text is all of it: a provider that reads it leaves nothing out");
                Assert.That(message.Clone().Is(message), Is.True);
                Assert.That(message.Clone().Parts.OfType<IntelligenceTextPart>().Select(part => part.IsContext), Is.EqualTo(new[] { false, true }));
                Assert.That(new IntelligenceTextPart("route: runs").Is(message.Parts[1]), Is.False, "the same words, said by the person");
            });
        }

        [Test]
        public void AnAnswerSaysWhetherReasoningWasDroppedTest()
        {
            var response = new IntelligenceConversationResponse { IsContinuationDropped = true };

            Assert.That(response.Clone().Is(response), Is.True);
            Assert.That(new IntelligenceConversationResponse { Message = response.Message }.Is(response), Is.False);
        }

        [Test]
        public void CapabilitiesSayWhatIsKnownAndFromWhereTest()
        {
            var known = IntelligenceCapabilities.Known((IntelligenceCapability.ToolCalling, IntelligenceCapabilityState.Supported));
            var probed = known.With(IntelligenceCapability.VisionInput, IntelligenceCapabilityState.Unsupported, IntelligenceCapabilitySource.Probed);

            Assert.Multiple(() =>
            {
                Assert.That(known.Supports(IntelligenceCapability.ToolCalling), Is.True);
                Assert.That(known.StateOf(IntelligenceCapability.VisionInput), Is.EqualTo(IntelligenceCapabilityState.Unknown), "what is not stated is not known");
                Assert.That(probed.SourceOf(IntelligenceCapability.VisionInput), Is.EqualTo(IntelligenceCapabilitySource.Probed));
                Assert.That(known.StateOf(IntelligenceCapability.VisionInput), Is.EqualTo(IntelligenceCapabilityState.Unknown), "With gives new capabilities");
                Assert.That(probed.Clone().Is(probed), Is.True);
            });
        }

        #endregion

        #region Tools

        private static IntelligenceConversationRequest Turn(params IntelligenceMessage[] messages)
        {
            return new IntelligenceConversationRequest { Messages = messages, MaximumOutputTokens = 100, Tools = [Weather()] };
        }

        private static IntelligenceToolDeclaration Weather()
        {
            return new IntelligenceToolDeclaration { Name = "weather", InputSchema = """{"type":"object"}""" };
        }

        private static IntelligenceMessage Calling(params string[] ids)
        {
            return new IntelligenceMessage { Role = IntelligenceRole.Assistant, Parts = ids.Select(id => (IntelligencePart)new IntelligenceToolCallPart(id, "weather", """{"city":"Haifa"}""")).ToList() };
        }

        private static IntelligenceMessage Saying(string text)
        {
            return new IntelligenceMessage { Role = IntelligenceRole.Assistant, Parts = [new IntelligenceTextPart(text)] };
        }

        private static IntelligenceMessage Answers(params string[] ids)
        {
            return IntelligenceMessage.Tools(ids.Select(id => new IntelligenceToolResultPart(id, "21 °C")).ToArray());
        }

        #endregion
    }
}
