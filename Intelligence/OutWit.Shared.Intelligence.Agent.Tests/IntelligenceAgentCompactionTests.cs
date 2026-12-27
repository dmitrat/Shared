using OutWit.Shared.Intelligence.Agent.Interfaces;
using OutWit.Shared.Intelligence.Agent.Model;
using OutWit.Shared.Intelligence.Agent.Tests.Fakes;
using OutWit.Shared.Intelligence.Providers.Exceptions;
using OutWit.Shared.Intelligence.Providers.Model;
using OutWit.Shared.Intelligence.Providers.Utils;

namespace OutWit.Shared.Intelligence.Agent.Tests;

/// <summary>
/// A conversation too long for its model: the older turns are summed up, by the service or by the model, the last stay word
/// for word, the conversation the host keeps stays whole, and a summary that does not come changes nothing.
/// </summary>
[TestFixture]
public sealed class IntelligenceAgentCompactionTests : IntelligenceAgentTestsBase
{
    #region Constants

    private const string SUMMARY = "They compare the cities; Haifa has 21.";

    // About 130 tokens by the library's guess.
    private static readonly string LONG = new('w', 390);

    #endregion

    #region Summary Tests

    [Test]
    public async Task OlderTurnsAreSummedUpAndTheLastStayTest()
    {
        var model = new ScriptedProvider();
        Answers(model, 300, 600, 1200);
        Says(model, SUMMARY, 1100);
        Answers(model, 500, 700);
        await using var session = Open(model, new IntelligenceAgentCompaction { AtTokens = 1000, KeepTurns = 1 });
        await Turns(session, 3);

        var events = await RunAsync(session, "Question 4");
        await RunAsync(session, "Question 5");

        var (asked, next, later) = (model.Requests[3], model.Requests[4], model.Requests[5]);
        var summary = session.Transcript.Single(message => message.SummaryTo is not null);
        Assert.Multiple(() =>
        {
            Assert.That(Words(asked.Messages).SkipLast(1), Is.EqualTo(new[] { "Question 1", "Answer 1", "Question 2", "Answer 2" }), "the last turn is not in what is summed up");
            Assert.That(asked.Messages[^1].Text, Does.Contain("asked you to remember").And.Contain("word for word: what the person asked and was not yet answered, and any plan not yet carried out"));
            Assert.That(asked.ToolChoice.Kind, Is.EqualTo(IntelligenceToolChoiceKind.None));
            Assert.That((asked.Instructions, asked.Tools.Count, asked.IsCompaction), Is.EqualTo((next.Instructions, next.Tools.Count, false)));

            Assert.That(next.Messages[0].Text, Is.EqualTo("What was said in this conversation before this point, summed up:\n" + SUMMARY));
            Assert.That(Words(next.Messages), Is.EqualTo(new[] { "", "Question 3", "Answer 3", "Question 4" }), "no person said the summary");
            Assert.That(next.Messages.Zip(later.Messages).All(pair => pair.First.Is(pair.Second)), Is.True, "and from there it only grows");

            Assert.That(Words(session.Transcript).Where(text => text.Length > 0), Is.EqualTo(Enumerable.Range(1, 5).SelectMany(turn => new[] { $"Question {turn}", $"Answer {turn}" })), "the conversation stays whole");
            Assert.That(summary.SummaryTo, Is.EqualTo(session.Transcript[3].Id));
            Assert.That(events[^1].Messages.Select(message => message.Id), Does.Contain(summary.Id), "and the host is handed the summary to keep");
            Assert.That(Kinds(events).Take(4), Is.EqualTo(new[]
            {
                IntelligenceAgentEventKind.TurnStarted, IntelligenceAgentEventKind.HistoryCompacting, IntelligenceAgentEventKind.HistoryCompacted, IntelligenceAgentEventKind.ModelRequestStarted
            }));
            Assert.That(events[2].Text, Is.EqualTo(SUMMARY));
            Assert.That(events[^1].Usage!.InputTokens, Is.EqualTo(1600), "it is paid for in the turn that needed it");
        });
    }

    [Test]
    public async Task AServiceThatSumsUpItselfIsAskedForItTest()
    {
        var model = new ScriptedProvider { Capabilities = Compacting() };
        Answers(model, 600, 1200);
        model.Then(_ => new IntelligenceConversationResponse
        {
            Message = new IntelligenceMessage { Role = IntelligenceRole.Assistant, Parts = [new IntelligenceTextPart(SUMMARY)], Continuation = "signed", ContinuationProvider = "scripted" },
            Usage = new IntelligenceUsage { InputTokens = 1200, OutputTokens = 90 }
        });
        Answers(model, 400);
        await using var session = Open(model, new IntelligenceAgentCompaction { AtTokens = 1000, KeepTurns = 0, Instructions = "Keep the cities." });
        await Turns(session, 2);

        await RunAsync(session, "Question 3");

        var (asked, next) = (model.Requests[2], model.Requests[3]);
        Assert.Multiple(() =>
        {
            Assert.That((asked.IsCompaction, asked.CompactionInstructions, asked.MaximumOutputTokens), Is.EqualTo((true, "Keep the cities.", 16000)));
            Assert.That(Words(asked.Messages), Is.EqualTo(new[] { "Question 1", "Answer 1", "Question 2", "Answer 2" }), "nothing is asked in words");
            Assert.That((next.Messages[0].Continuation, next.Messages[0].ContinuationProvider), Is.EqualTo(("signed", "scripted")), "what the service signed goes back to it");
            Assert.That(next.Messages, Has.Count.EqualTo(2));
            Assert.That(next.IsCompaction, Is.False);
        });
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task AServiceThatWouldNotIsReplacedByItsModelTest(bool isMissing)
    {
        var model = new ScriptedProvider { Capabilities = Compacting() };
        Answers(model, 600, 1200);
        model.Then(request => throw (isMissing ? new IntelligenceCapabilityException(null, IntelligenceCapability.Compaction) : Refused()));
        Says(model, SUMMARY, 1200);
        Answers(model, 400);
        await using var session = Open(model, new IntelligenceAgentCompaction { AtTokens = 1000, Instructions = "Keep the cities." });
        await Turns(session, 2);

        await RunAsync(session, "Question 3");

        Assert.That(model.Requests[3].Messages[^1].Text, Is.EqualTo("Keep the cities."), "the host's words, asked of the model");
        Assert.That(model.Requests[4].Messages[0].SummaryTo, Is.Not.Null);
    }

    [TestCase("cut")]
    [TestCase("empty")]
    [TestCase("unreachable")]
    public async Task ASummaryThatDoesNotComeChangesNothingTest(string how)
    {
        var model = new ScriptedProvider();
        Answers(model, 600, 1200);
        model.Then(_ => how == "unreachable" ? throw new IntelligenceTransportException(null, IntelligenceTransportErrorCode.Network) : new IntelligenceConversationResponse
        {
            Message = new IntelligenceMessage { Role = IntelligenceRole.Assistant, Parts = [new IntelligenceTextPart(how == "cut" ? "They comp" : "  ")] },
            Stop = how == "cut" ? IntelligenceConversationStopKind.OutputLimit : IntelligenceConversationStopKind.Complete
        });
        model.Then(_ => Counted(ScriptedProvider.Calls(("a", "weather", """{"city":"Haifa"}""")), 1250));
        Answers(model, 1300);
        await using var session = Open(model, new IntelligenceAgentCompaction { AtTokens = 1000, KeepTurns = 0 });
        await Turns(session, 2);

        var events = await RunAsync(session, "Question 3");

        Assert.Multiple(() =>
        {
            Assert.That(events[^1].Text, Is.EqualTo("Answer 3"));
            Assert.That(model.Requests, Has.Count.EqualTo(5), "it is not tried again in the same turn");
            Assert.That(Words(model.Requests[3].Messages), Is.EqualTo(new[] { "Question 1", "Answer 1", "Question 2", "Answer 2", "Question 3" }));
            Assert.That(Kinds(events), Does.Not.Contain(IntelligenceAgentEventKind.HistoryCompacted));
            Assert.That(session.Transcript.All(message => message.SummaryTo is null), Is.True);
        });
    }

    [Test]
    public async Task WhatWasCountedBeforeASummaryHoldsNoMoreTest()
    {
        var model = new ScriptedProvider();
        Answers(model, 600, 1200);
        Says(model, SUMMARY, 1200);
        model.Then(_ =>
        {
            var calls = ScriptedProvider.Calls(("a", "weather", """{"city":"Haifa"}"""));
            calls.Usage = new IntelligenceUsage();
            return calls;
        });
        Answers(model, 500);
        await using var session = Open(model, new IntelligenceAgentCompaction { AtTokens = 1000, KeepTurns = 1 });
        await Turns(session, 2);

        var events = await RunAsync(session, "Question 3");

        Assert.That(events[^1].Text, Is.EqualTo("Answer 3"), "a server that did not count is no reason to sum up again");
        Assert.That(model.Requests, Has.Count.EqualTo(5));
    }

    [Test]
    public async Task ASummaryIsNotSaidToThePersonNorCountedAgainstTheTurnsTimeTest()
    {
        var model = new ScriptedProvider();
        Answers(model, 600, 1200);
        model.Then(_ =>
        {
            Thread.Sleep(600);
            return Said(SUMMARY, 1200);
        });
        Answers(model, 400);
        await using var session = Open(model, new IntelligenceAgentCompaction { AtTokens = 1000 }, budget: new IntelligenceAgentBudget { TurnTimeout = TimeSpan.FromMilliseconds(500) });
        await Turns(session, 2);

        var events = await RunAsync(session, "Question 3");

        Assert.That(events[^1].Kind, Is.EqualTo(IntelligenceAgentEventKind.TurnCompleted));
        Assert.That(string.Concat(events.Where(item => item.Kind == IntelligenceAgentEventKind.TextDelta).Select(item => item.Text)), Is.EqualTo("Answer 3"));
    }

    #endregion

    #region Cut Tests

    [Test]
    public async Task TurnsThatWouldTakeHalfTheRoomDoNotStayTest()
    {
        var model = new ScriptedProvider();
        Says(model, "Answer 1 " + LONG, 300);
        Says(model, "Answer 2 " + LONG + LONG + LONG + LONG, 800);
        Answers(model, 1100);
        Says(model, SUMMARY, 1200);
        Answers(model, 400);
        await using var session = Open(model, new IntelligenceAgentCompaction { AtTokens = 1000, KeepTurns = 2 });
        await Turns(session, 3);

        await RunAsync(session, "Question 4");

        Assert.That(Words(model.Requests[4].Messages), Is.EqualTo(new[] { "", "Question 3", "Answer 3", "Question 4" }), "the second turn alone is more than half of the limit");
    }

    [Test]
    public async Task FewerTurnsStayWhereTheOldestAreShortTest()
    {
        var model = new ScriptedProvider();
        Answers(model, 100);
        Says(model, "Answer 2 " + LONG + LONG, 700);
        Answers(model, 1100);
        Says(model, SUMMARY, 1200);
        Answers(model, 400);
        await using var session = Open(model, new IntelligenceAgentCompaction { AtTokens = 1000, KeepTurns = 2 });
        await RunAsync(session, "Question 1");
        await RunAsync(session, "Question 2");
        await RunAsync(session, "Question 3");

        await RunAsync(session, "Question 4");

        Assert.That(Words(model.Requests[4].Messages), Is.EqualTo(new[] { "", "Question 3", "Answer 3", "Question 4" }), "the first turn alone is not worth a summary");
    }

    [Test]
    public async Task WhereASummaryWouldGiveNothingBackNoneIsMadeTest()
    {
        var model = new ScriptedProvider();
        Answers(model, 5000, 5100);
        await using var session = Open(model, new IntelligenceAgentCompaction { AtTokens = 4000 });

        var first = await RunAsync(session, "Hi");
        var second = await RunAsync(session, "Hi again");

        Assert.That(Kinds(first).Concat(Kinds(second)), Does.Not.Contain(IntelligenceAgentEventKind.HistoryCompacting), "the tools and the instructions take the room, not the words");
    }

    [Test]
    public async Task ATurnGrownLongSumsUpTheTurnsBeforeItAndStaysWholeTest()
    {
        var page = new ChangingState("page") { Text = "route: runs", Revision = 1 };
        var model = new ScriptedProvider();
        Answers(model, 300);
        model.Then(_ => Counted(ScriptedProvider.Calls(("a", "weather", """{"city":"Haifa"}""")), 1100));
        Says(model, SUMMARY, 500);
        model.ThenSay("21 °C.");
        await using var session = Open(model, new IntelligenceAgentCompaction { AtTokens = 1000 }, context: [page]);
        await Turns(session, 1);

        await RunAsync(session, "Weather?");

        var next = model.Requests[^1].Messages;
        Assert.Multiple(() =>
        {
            Assert.That(next.Select(message => message.Role), Is.EqualTo(new[] { IntelligenceRole.User, IntelligenceRole.User, IntelligenceRole.Assistant, IntelligenceRole.Tool, IntelligenceRole.User }));
            Assert.That(next[1].Words, Is.EqualTo("Weather?"));
            Assert.That(next[1].Text, Does.Contain("has not changed"), "what was said is not said otherwise");
            Assert.That(next[^1].Text, Does.Contain("route: runs"), "the state was told in the turn summed up, so it is told again");
            Assert.That(next[^1].Words, Is.Empty);
            Assert.That(next[^1].Text, Does.EndWith("asks nothing: go on with what the person asked."), "a small model answers what it reads last");
            Assert.That(IntelligenceConversationCheck.Problem(Next(session), 100), Is.Null);
        });
    }

    [Test]
    public async Task TheStateToldBeforeASummaryIsToldAgainTest()
    {
        var page = new ChangingState("page") { Text = "route: runs", Revision = 1 };
        var model = new ScriptedProvider();
        Answers(model, 600, 1200);
        Says(model, SUMMARY, 1200);
        Answers(model, 400, 500);
        await using var session = Open(model, new IntelligenceAgentCompaction { AtTokens = 1000, KeepTurns = 1 }, context: [page]);
        await Turns(session, 2);

        await RunAsync(session, "Question 3");
        await RunAsync(session, "Question 4");

        Assert.That(model.Requests[3].Messages[^1].Text, Does.Contain("route: runs"));
        Assert.That(model.Requests[4].Messages[^1].Text, Does.Contain("has not changed"), "and once is enough");
    }

    #endregion

    #region Refusal Tests

    [Test]
    public async Task ARequestRefusedAsTooLongGoesOnFromASummaryTest()
    {
        var model = new ScriptedProvider();
        Answers(model, 300, 600);
        model.Then(_ => throw Full());
        Says(model, SUMMARY, 500);
        Answers(model, 200);
        await using var session = Open(model, new IntelligenceAgentCompaction());
        await Turns(session, 2);

        var events = await RunAsync(session, "Question 3");

        Assert.That(events[^1].Text, Is.EqualTo("Answer 3"));
        Assert.That(Words(model.Requests[^1].Messages), Is.EqualTo(new[] { "", "Question 3" }), "all that can be summed up is: what stayed did not fit");
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task WhatIsTooLongToBeSummedUpAtOnceIsSummedUpInPartsTest(bool isRefused)
    {
        var model = new ScriptedProvider();
        Answers(model, 300, 400, 500, 600);
        model.Then(_ => throw Full());
        model.Then(_ => isRefused ? throw Full() : Cut("They comp"));
        Says(model, "The first two.", 400);
        model.Then(_ => throw Full());
        Says(model, "All four.", 400);
        Answers(model, 200);
        await using var session = Open(model, new IntelligenceAgentCompaction());
        await Turns(session, 4);

        var events = await RunAsync(session, "Question 5");

        Assert.Multiple(() =>
        {
            Assert.That(events[^1].Text, Is.EqualTo("Answer 5"));
            Assert.That(Words(model.Requests[5].Messages).Count(text => text.StartsWith("Question", StringComparison.Ordinal)), Is.EqualTo(4), "all of it was too long");
            Assert.That(Words(model.Requests[6].Messages).SkipLast(1), Is.EqualTo(new[] { "Question 1", "Answer 1", "Question 2", "Answer 2" }), "the first half is not");
            Assert.That(Words(model.Requests[7].Messages), Is.EqualTo(new[] { "", "Question 3", "Answer 3", "Question 4", "Answer 4", "Question 5" }));
            Assert.That(Words(model.Requests[8].Messages).SkipLast(1), Is.EqualTo(new[] { "", "Question 3", "Answer 3", "Question 4", "Answer 4" }), "then the rest, with the first summary");
            Assert.That(Words(model.Requests[9].Messages), Is.EqualTo(new[] { "", "Question 5" }));
            Assert.That(Kinds(events).Count(kind => kind == IntelligenceAgentEventKind.HistoryCompacted), Is.EqualTo(2));
        });
    }

    [TestCase("Answer 3 is cu")]
    [TestCase("")]
    public async Task AnAnswerThatMetTheEndOfTheContextIsGivenAgainFromASummaryTest(string cut)
    {
        var model = new ScriptedProvider();
        Answers(model, 300, 600);
        model.Then(_ => Cut(cut));
        Says(model, SUMMARY, 500);
        Says(model, "Answer 3", 200);
        await using var session = Open(model, new IntelligenceAgentCompaction());
        await Turns(session, 2);

        var events = await RunAsync(session, "Question 3");

        Assert.Multiple(() =>
        {
            Assert.That((events[^1].Ending, events[^1].Text), Is.EqualTo((IntelligenceTurnEnding.Completed, "Answer 3")));
            Assert.That(Kinds(events).Contains(IntelligenceAgentEventKind.AnswerReplaced), Is.EqualTo(cut.Length > 0), "what the person read of it is taken back");
            Assert.That(Words(model.Requests[^1].Messages), Is.EqualTo(new[] { "", "Question 3" }));
            Assert.That(Words(session.Transcript), Does.Not.Contain("Answer 3 is cu"));
        });
    }

    [TestCase(false, 1)]
    [TestCase(true, 0)]
    public async Task AnAnswerThatCannotBeGivenAgainStaysAsFarAsItCameTest(bool isWanted, int turns)
    {
        var model = new ScriptedProvider();
        Answers(model, Enumerable.Repeat(300, turns).ToArray());
        model.Then(_ => Cut("Answer 3 is cu"));
        await using var session = Open(model, isWanted ? new IntelligenceAgentCompaction() : null);
        await Turns(session, turns);

        var events = await RunAsync(session, "Question 3");

        Assert.That(events[^1].Ending, Is.EqualTo(IntelligenceTurnEnding.ContextFull));
        Assert.That(Words(session.Transcript), Does.Contain("Answer 3 is cu"));
        Assert.That(model.Requests, Has.Count.EqualTo(turns + 1));
    }

    [TestCase(false, 1)]
    [TestCase(true, 0)]
    public async Task ARequestThatCannotBeMadeShorterEndsTheTurnTest(bool isWanted, int turns)
    {
        var model = new ScriptedProvider();
        Answers(model, Enumerable.Repeat(300, turns).ToArray());
        model.Then(_ => throw Full());
        await using var session = Open(model, isWanted ? new IntelligenceAgentCompaction() : null);
        await Turns(session, turns);

        var events = await RunAsync(session, "A very long question");

        Assert.That(events[^1].Ending, Is.EqualTo(IntelligenceTurnEnding.ContextFull));
        Assert.That(model.Requests, Has.Count.EqualTo(turns + 1));
    }

    [Test]
    public async Task ASummaryMadeForATurnNotAnsweredIsKeptTest()
    {
        var model = new ScriptedProvider();
        Answers(model, 600, 1200);
        Says(model, SUMMARY, 1200);
        model.Then(_ => throw new IntelligenceTransportException(null, IntelligenceTransportErrorCode.Network));
        Answers(model, 400);
        await using var session = Open(model, new IntelligenceAgentCompaction { AtTokens = 1000, KeepTurns = 0 });
        await Turns(session, 2);

        var failed = await RunAsync(session, "Question 3");
        await RunAsync(session, "Question 3 again");

        Assert.Multiple(() =>
        {
            Assert.That(failed[^1].Messages.Select(message => message.SummaryTo), Is.EqualTo(new[] { session.Transcript[3].Id }), "the host keeps it, and nothing else of the turn");
            Assert.That(Words(model.Requests[^1].Messages), Is.EqualTo(new[] { "", "Question 3 again" }));
            Assert.That(model.Requests, Has.Count.EqualTo(5), "it is not paid for twice");
        });
    }

    #endregion

    #region Restore Tests

    [Test]
    public async Task AKeptConversationGoesOnFromItsSummaryAndIsSummedUpAgainTest()
    {
        var first = new ScriptedProvider();
        Answers(first, 600, 1200);
        Says(first, SUMMARY, 1200);
        Answers(first, 400);
        IReadOnlyList<IntelligenceMessage> kept;
        await using (var session = Open(first, new IntelligenceAgentCompaction { AtTokens = 1000, KeepTurns = 1 }))
        {
            await Turns(session, 2);
            await RunAsync(session, "Question 3");
            kept = IntelligenceMessageJson.Read(IntelligenceMessageJson.Write(session.Transcript));
        }

        var second = new ScriptedProvider();
        second.Then(_ => Said("Answer 4 " + LONG, 1500));
        Says(second, "The second summary.", 1500);
        second.ThenSay("Answer 5");
        await using var opened = Open(second, new IntelligenceAgentCompaction { AtTokens = 1000, KeepTurns = 1 }, history: kept);
        await RunAsync(opened, "Question 4");
        await RunAsync(opened, "Question 5");

        Assert.Multiple(() =>
        {
            Assert.That(Words(second.Requests[0].Messages), Is.EqualTo(new[] { "", "Question 2", "Answer 2", "Question 3", "Answer 3", "Question 4" }));
            Assert.That(second.Requests[0].Messages[0].Text, Does.Contain(SUMMARY));
            Assert.That(Words(second.Requests[1].Messages).SkipLast(1), Is.EqualTo(new[] { "", "Question 2", "Answer 2", "Question 3", "Answer 3" }), "the first summary is part of the second");
            Assert.That(second.Requests[2].Messages.Count(message => message.SummaryTo is not null), Is.EqualTo(1), "only the newest goes");
            Assert.That(second.Requests[2].Messages[0].Text, Does.Contain("The second summary."));
            Assert.That(opened.Transcript.Count(message => message.SummaryTo is not null), Is.EqualTo(2));
        });
    }

    [Test]
    public async Task AHostThatKeepsOnlyWhatIsNotSummedUpGoesOnTooTest()
    {
        IntelligenceMessage[] kept =
        [
            IntelligenceMessage.User("Question 2"), Said("Answer 2", 0).Message,
            new() { Role = IntelligenceRole.User, Parts = [new IntelligenceTextPart(SUMMARY) { IsContext = true }], SummaryTo = "gone" }
        ];
        var model = new ScriptedProvider().ThenSay("Fine.");
        await using var session = Open(model, null, history: kept);

        await RunAsync(session, "Question 3");

        Assert.That(Words(model.Requests[0].Messages), Is.EqualTo(new[] { "", "Question 2", "Answer 2", "Question 3" }));
    }

    #endregion

    #region Limit Tests

    [TestCase(null, 10000, 1000, 8100, true)]
    [TestCase(null, 10000, 1000, 7900, false)]
    [TestCase(null, 10000, 6000, 5100, true)]
    [TestCase(4000, 10000, 1000, 3300, true)]
    [TestCase(null, null, 1000, 90000, false)]
    public async Task TheLimitIsTheModelsContextLessRoomForAnAnswerTest(int? given, int? context, int answer, int used, bool isSummed)
    {
        var model = new ScriptedCatalog { Model = new IntelligenceModelInfo { Id = "m", ContextTokens = context, GivenContextTokens = given } };
        Says(model, "Answer 1 " + string.Concat(Enumerable.Repeat(LONG, 10)), used);
        if (isSummed)
            Says(model, SUMMARY, 100);
        Answers(model, 100, 200);
        await using var session = Open(model, new IntelligenceAgentCompaction(), budget: new IntelligenceAgentBudget { MaximumOutputTokens = answer });
        await Turns(session, 1);

        var events = await RunAsync(session, "Question 2");
        await RunAsync(session, "Question 3");

        Assert.That(Kinds(events).Contains(IntelligenceAgentEventKind.HistoryCompacted), Is.EqualTo(isSummed));
        Assert.That(model.Asked, Is.EqualTo(new string?[] { null }), "the connection's model, asked for once");
    }

    [Test]
    public async Task AModelNotLoadedYetIsAskedForAgainTest()
    {
        var model = new ScriptedCatalog { Model = new IntelligenceModelInfo { Id = "m", ContextTokens = 100000, IsLoaded = false } };
        Answers(model, 3300, 3400);
        Says(model, SUMMARY, 100);
        Answers(model, 200);
        await using var session = Open(model, new IntelligenceAgentCompaction(), budget: new IntelligenceAgentBudget { MaximumOutputTokens = 500 });
        await Turns(session, 1);
        await RunAsync(session, "Question 2 " + string.Concat(Enumerable.Repeat(LONG, 10)));
        model.Model = new IntelligenceModelInfo { Id = "m", ContextTokens = 100000, GivenContextTokens = 4096, IsLoaded = true };

        var events = await RunAsync(session, "Question 3");

        Assert.That(Kinds(events), Does.Contain(IntelligenceAgentEventKind.HistoryCompacted));
    }

    [TestCase(0, 2)]
    [TestCase(100, -1)]
    public void ALimitThatCannotHoldIsRefusedTest(int at, int keep)
    {
        Assert.That(() => Open(new ScriptedProvider(), new IntelligenceAgentCompaction { AtTokens = at, KeepTurns = keep }), Throws.InstanceOf<ArgumentOutOfRangeException>());
    }

    #endregion

    #region Tools

    private IIntelligenceAgentSession Open(ScriptedProvider model, IntelligenceAgentCompaction? compaction, IReadOnlyList<IntelligenceMessage>? history = null,
        IReadOnlyList<IIntelligenceContextProvider>? context = null, IntelligenceAgentBudget? budget = null)
    {
        return Runtime().OpenSession(new IntelligenceAgentSessionOptions
        {
            Provider = model, Instructions = "You operate a weather application.", Compaction = compaction, History = history ?? [], Context = context ?? [],
            Budget = budget ?? new IntelligenceAgentBudget()
        });
    }

    // Turns of a question of some length and its answer.
    private static async Task Turns(IIntelligenceAgentSession session, int count)
    {
        for (var turn = 1; turn <= count; turn++)
            await RunAsync(session, $"Question {turn} {LONG}");
    }

    private int m_answers;

    [SetUp]
    public void Begin()
    {
        m_answers = 0;
    }

    private void Answers(ScriptedProvider model, params int[] tokens)
    {
        foreach (var count in tokens)
            Says(model, $"Answer {++m_answers}", count);
    }

    private void Says(ScriptedProvider model, string text, int tokens)
    {
        if (text.StartsWith("Answer ", StringComparison.Ordinal))
            m_answers = int.Parse(text.Split(' ')[1]);

        model.Then(_ => Said(text, tokens));
    }

    private static IntelligenceConversationResponse Said(string text, int tokens)
    {
        return Counted(new IntelligenceConversationResponse { Message = new IntelligenceMessage { Role = IntelligenceRole.Assistant, Parts = [new IntelligenceTextPart(text)] }, ModelId = "scripted" }, tokens);
    }

    private static IntelligenceConversationResponse Counted(IntelligenceConversationResponse response, int tokens)
    {
        response.Usage = new IntelligenceUsage { InputTokens = tokens, OutputTokens = 0 };
        return response;
    }

    private static IntelligenceConversationResponse Cut(string text)
    {
        var response = Said(text, 900);
        response.Stop = IntelligenceConversationStopKind.ContextFull;
        return response;
    }

    private static IntelligenceCapabilities Compacting()
    {
        return IntelligenceCapabilities.Known((IntelligenceCapability.ToolCalling, IntelligenceCapabilityState.Supported), (IntelligenceCapability.Compaction, IntelligenceCapabilityState.Supported));
    }

    private static IntelligenceTransportException Refused()
    {
        return new IntelligenceTransportException(null, IntelligenceTransportErrorCode.Rejected);
    }

    private static IntelligenceTransportException Full()
    {
        return new IntelligenceTransportException(null, IntelligenceTransportErrorCode.Rejected, 400, null, isContextFull: true);
    }

    // The words of each message, without what makes them long.
    private static string[] Words(IEnumerable<IntelligenceMessage> messages)
    {
        return messages.Select(message => message.Words.Replace(LONG, string.Empty).Trim()).ToArray();
    }

    #endregion
}
