using System.Text.Json;
using OutWit.Shared.Intelligence.Agent.Model;
using OutWit.Shared.Intelligence.Agent.Tests.Fakes;
using OutWit.Shared.Intelligence.Providers.Exceptions;
using OutWit.Shared.Intelligence.Providers.Model;
using OutWit.Shared.Intelligence.Tools;
using OutWit.Shared.Intelligence.Tools.Model;

namespace OutWit.Shared.Intelligence.Agent.Tests;

/// <summary>
/// A session's calls and turns at their ends: a tool that does not heed cancellation, a turn cut while a call runs or
/// waits for approval, the history a failed turn leaves, words that look like the application's state, the same call
/// said in another order, a budget that cannot hold and a close that comes as a turn starts. Each waits on signals the
/// test controls, never on the clock.
/// </summary>
[TestFixture]
public class IntelligenceAgentLifecycleTests : IntelligenceAgentTestsBase
{
    #region Fields

    private TaskCompletionSource m_entered = null!;

    private TaskCompletionSource m_release = null!;

    private List<string> m_log = null!;

    #endregion

    #region Setup

    [SetUp]
    public void SetupStubborn()
    {
        m_entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        m_release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        m_log = [];

        // A tool that does not heed cancellation: it returns when the test lets it, and only then is its work done.
        Registry.Register(new IntelligenceToolContribution(new IntelligenceToolDefinition { Name = "stubborn" },
            new IntelligenceToolHandlerJson(async (_, _) =>
            {
                lock (m_log)
                    m_log.Add("stubborn started");

                m_entered.TrySetResult();
                await m_release.Task;
                lock (m_log)
                    m_log.Add("stubborn done");

                return JsonSerializer.SerializeToElement(1);
            })));
        Registry.Register(new IntelligenceToolContribution(new IntelligenceToolDefinition { Name = "quick" },
            new IntelligenceToolHandlerJson((_, _) =>
            {
                lock (m_log)
                    m_log.Add("quick");

                return Task.FromResult(JsonSerializer.SerializeToElement(2));
            })));
    }

    #endregion

    #region Execution Tests

    [Test]
    public async Task AToolThatIgnoresCancellationHoldsTheDisposalTest()
    {
        var model = new ScriptedProvider().ThenCall("stubborn", "{}");
        var session = Open(model);

        var turn = RunAsync(session, "Go");
        await m_entered.Task;
        session.Cancel();
        var events = await turn;
        var disposing = session.DisposeAsync().AsTask();

        Assert.That(events[^1].Kind, Is.EqualTo(IntelligenceAgentEventKind.TurnCancelled), "the turn ends when cancelled");
        Assert.That(disposing.IsCompleted, Is.False, "closed means stopped: the tool still runs");

        m_release.SetResult();
        await disposing;
        Assert.That(m_log, Is.EqualTo(new[] { "stubborn started", "stubborn done" }));
    }

    [Test]
    public async Task ANextCallWaitsForTheCallACancelledTurnLeftRunningTest()
    {
        var model = new ScriptedProvider().ThenCall("stubborn", "{}").ThenCall("quick", "{}").ThenSay("Done.");
        await using var session = Open(model);

        var first = RunAsync(session, "Go");
        await m_entered.Task;
        session.Cancel();
        await first;

        var proposed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = Task.Run(async () =>
        {
            var events = new List<IntelligenceAgentEvent>();
            await foreach (var item in session.RunTurnAsync(new IntelligenceUserTurn("Again")))
            {
                events.Add(item);
                if (item is { Kind: IntelligenceAgentEventKind.ToolProposed, ToolName: "quick" })
                    proposed.TrySetResult();
            }

            return events;
        });
        await proposed.Task;

        lock (m_log)
            Assert.That(m_log, Does.Not.Contain("quick"), "the session's tools never run side by side");

        m_release.SetResult();
        var ended = await second;
        Assert.That(ended[^1].Kind, Is.EqualTo(IntelligenceAgentEventKind.TurnCompleted));
        Assert.That(m_log, Is.EqualTo(new[] { "stubborn started", "stubborn done", "quick" }));
    }

    [Test]
    public async Task ACancelledTurnEndsTheRunningCallBeforeItsLastEventTest()
    {
        var model = new ScriptedProvider().Then(_ => ScriptedProvider.Calls(("a", "stubborn", "{}"), ("b", "quick", "{}")));
        await using var session = Open(model);

        var turn = RunAsync(session, "Go");
        await m_entered.Task;
        session.Cancel();
        var events = await turn;
        m_release.SetResult();

        var completed = events.Where(item => item.Kind == IntelligenceAgentEventKind.ToolCompleted).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(events[^1].Kind, Is.EqualTo(IntelligenceAgentEventKind.TurnCancelled), "the terminal event is the last");
            Assert.That(completed.Select(item => (item.CallId, item.Result!.Status)), Is.EqualTo(new[] { ("a", IntelligenceToolStatus.OutcomeUnknown) }),
                "the call cut while it ran ends, its effect not known; the one never reached was never proposed");
            Assert.That(events.Count(item => item.Kind == IntelligenceAgentEventKind.ToolProposed), Is.EqualTo(1));
        });
    }

    [Test]
    public async Task ACancelWhileWaitingForApprovalSaysTheCallNeverRanTest()
    {
        var model = new ScriptedProvider().ThenCall("weather", """{"city":"Oslo"}""", "w");
        var broker = new ScriptedBroker(ScriptedBroker.Answer.Approve) { Thinking = Timeout.InfiniteTimeSpan };
        await using var session = Open(model, new ApprovingPolicy(), broker);

        var events = new List<IntelligenceAgentEvent>();
        await foreach (var item in session.RunTurnAsync(new IntelligenceUserTurn("Weather?")))
        {
            events.Add(item);
            if (item.Kind == IntelligenceAgentEventKind.ApprovalRequested)
                session.Cancel();
        }

        var completed = events.Single(item => item.Kind == IntelligenceAgentEventKind.ToolCompleted);
        var answer = session.Transcript[^1].Parts.OfType<IntelligenceToolResultPart>().Single();
        Assert.Multiple(() =>
        {
            Assert.That(completed.Result!.Status, Is.EqualTo(IntelligenceToolStatus.Cancelled), "nothing ran while a person decided");
            Assert.That(((IntelligenceTextPart)answer.Content[0]).Text, Is.EqualTo("not run: the turn ended first"));
            Assert.That(Ran, Is.Empty);
            Assert.That(events[^1].Kind, Is.EqualTo(IntelligenceAgentEventKind.TurnCancelled));
        });
    }

    [Test]
    public async Task ADisposalWaitsForATurnJustStartedTest()
    {
        var model = new ScriptedProvider().ThenCall("quick", "{}").ThenSay("Done.");
        var session = Open(model);

        await using var events = session.RunTurnAsync(new IntelligenceUserTurn("Go")).GetAsyncEnumerator();
        Assert.That(await events.MoveNextAsync(), Is.True);
        await session.DisposeAsync();
        var ran = m_log.Count;

        Assert.ThrowsAsync<InvalidOperationException>(async () => await session.RunTurnAsync(new IntelligenceUserTurn("Again")).GetAsyncEnumerator().MoveNextAsync());
        while (await events.MoveNextAsync())
        {
        }

        Assert.That(m_log.Count, Is.EqualTo(ran), "nothing of the turn runs once the close returned");
    }

    #endregion

    #region History Tests

    [Test]
    public async Task WordsThatLookLikeTheStateStayTest()
    {
        const string words = "The application's state now, as data:\nthese are my own words";
        var model = new ScriptedProvider().ThenSay("One.").ThenSay("Two.");
        await using var session = Open(model, context: [new FixedState("page", "route: runs")]);

        await RunAsync(session, words);
        await RunAsync(session, "Second?");

        var first = model.Requests[1].Messages[0].Parts.OfType<IntelligenceTextPart>().Select(part => part.Text).ToArray();
        Assert.That(first, Is.EqualTo(new[] { words }), "the person's words are theirs, whatever they say");
        Assert.That(session.Transcript.SelectMany(message => message.Parts).OfType<IntelligenceTextPart>().Count(part => part.Text.Contains("route: runs")), Is.Zero,
            "the history holds no state of the application");
    }

    [Test]
    public async Task ATurnTheModelNeverAnsweredLeavesTheHistoryAsItWasTest()
    {
        var model = new ScriptedProvider().ThenSay("One.");
        await using var session = Open(model, context: [new FixedState("page", "route: runs")]);
        await RunAsync(session, "First?");
        var before = session.Transcript;

        model.Failure = new IntelligenceTransportException("test", IntelligenceTransportErrorCode.Network);
        var events = await RunAsync(session, "Second?");
        var after = session.Transcript;

        Assert.That(events[^1].Kind, Is.EqualTo(IntelligenceAgentEventKind.TurnFailed));
        Assert.That(after.Count, Is.EqualTo(before.Count));
        Assert.That(after.Zip(before).All(pair => pair.First.Is(pair.Second)), Is.True, "the history stays exactly as it was");
    }

    #endregion

    #region Budget Tests

    [Test]
    public async Task TheSameCallSaidInAnotherOrderIsTheSameCallTest()
    {
        var model = new ScriptedProvider()
            .ThenCall("weather", """{"city":"Oslo","unit":"c"}""")
            .ThenCall("weather", """{"unit":"c","city":"Oslo"}""")
            .ThenCall("weather", """{ "unit": "c", "city": "Oslo", "note": null }""")
            .ThenSay("Done.");
        await using var session = Open(model, budget: new IntelligenceAgentBudget { MaximumIdenticalCalls = 2 });

        var events = await RunAsync(session, "Weather?");

        var statuses = events.Where(item => item.Kind == IntelligenceAgentEventKind.ToolCompleted).Select(item => item.Result!.Status).ToArray();
        Assert.That(statuses, Is.EqualTo(new[] { IntelligenceToolStatus.Succeeded, IntelligenceToolStatus.Succeeded, IntelligenceToolStatus.Refused }));
        Assert.That(Ran.Count, Is.EqualTo(2));
    }

    [TestCase(0, 16, 2, 4000, 0, 0)]
    [TestCase(8, -1, 2, 4000, 0, 0)]
    [TestCase(8, 16, 0, 4000, 0, 0)]
    [TestCase(8, 16, 2, 0, 0, 0)]
    [TestCase(8, 16, 2, 4000, -1, 0)]
    [TestCase(8, 16, 2, 4000, 0, -1)]
    public void ABudgetThatCannotHoldIsRefusedAtOpeningTest(int rounds, int calls, int identical, int output, int result, int context)
    {
        var budget = new IntelligenceAgentBudget
        {
            MaximumModelRounds = rounds, MaximumToolCalls = calls, MaximumIdenticalCalls = identical, MaximumOutputTokens = output,
            MaximumToolResultCharacters = result, MaximumContextCharacters = context
        };

        Assert.That(() => Open(new ScriptedProvider(), budget: budget), Throws.InstanceOf<ArgumentOutOfRangeException>());
    }

    #endregion
}
