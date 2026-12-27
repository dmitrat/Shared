using System.Text.Json;
using OutWit.Shared.Intelligence.Agent.Model;
using OutWit.Shared.Intelligence.Agent.Tests.Fakes;
using OutWit.Shared.Intelligence.Providers.Model;
using OutWit.Shared.Intelligence.Providers.Utils;
using OutWit.Shared.Intelligence.Tools;
using OutWit.Shared.Intelligence.Tools.Model;

namespace OutWit.Shared.Intelligence.Agent.Tests;

/// <summary>
/// A turn at its edges: an answer with nothing in it, calls in an answer marked complete, arguments that are no object,
/// a tool the model was not offered, the application's state of earlier turns, a round cut short, a person's time to
/// decide, a time the timer cannot hold and a state that never comes.
/// </summary>
[TestFixture]
public class IntelligenceAgentTurnTests : IntelligenceAgentTestsBase
{
    #region Answer Tests

    [Test]
    public async Task AnEmptyAnswerFailsTheTurnAndLeavesNothingTest()
    {
        var model = new ScriptedProvider().Then(_ => new IntelligenceConversationResponse
        {
            Message = new IntelligenceMessage { Role = IntelligenceRole.Assistant, Parts = [] }, Stop = IntelligenceConversationStopKind.Complete, ModelId = "scripted"
        });
        await using var session = Open(model);

        var events = await RunAsync(session, "Hi");

        Assert.That((events[^1].Kind, events[^1].Text), Is.EqualTo((IntelligenceAgentEventKind.TurnFailed, "the model gave an empty answer")));
        Assert.That(session.Transcript, Is.Empty, "a turn the model never answered leaves nothing");
    }

    [Test]
    public async Task CallsInAnAnswerMarkedCompleteAreRunTest()
    {
        var model = new ScriptedProvider().Then(_ => new IntelligenceConversationResponse
        {
            Message = ScriptedProvider.Calls(("c1", "weather", """{"city":"Haifa"}""")).Message, Stop = IntelligenceConversationStopKind.Complete, ModelId = "scripted"
        }).ThenSay("21 °C.");
        await using var session = Open(model);

        var events = await RunAsync(session, "Weather?");

        Assert.That(Ran, Is.EqualTo(new[] { "weather" }));
        Assert.That(events[^1].Kind, Is.EqualTo(IntelligenceAgentEventKind.TurnCompleted));
        Assert.That(IntelligenceConversationCheck.Problem(Next(session), 10000), Is.Null);
    }

    [Test]
    public async Task ArgumentsThatAreNoObjectAreRefusedAndTheHistoryStaysSoundTest()
    {
        var model = new ScriptedProvider().ThenCall("weather", "not json", "c1").ThenCall("weather", "[1, 2]", "c1").ThenSay("Sorry.");
        await using var session = Open(model);

        var events = await RunAsync(session, "Weather?");

        Assert.Multiple(() =>
        {
            Assert.That(Ran, Is.Empty);
            Assert.That(events.Where(item => item.Kind == IntelligenceAgentEventKind.ToolCompleted).Select(item => item.Result!.Status),
                Is.EqualTo(new[] { IntelligenceToolStatus.InvalidArguments, IntelligenceToolStatus.InvalidArguments }));
            var calls = session.Transcript.SelectMany(message => message.ToolCalls).ToList();
            Assert.That(calls.Select(call => call.CallId).Distinct().Count(), Is.EqualTo(2), "a repeated id is made unique");
            Assert.That(calls.Select(call => call.Arguments), Is.All.EqualTo("{}"));
            Assert.That(IntelligenceConversationCheck.Problem(Next(session), 10000), Is.Null);
        });
    }

    #endregion

    #region Offer Tests

    [Test]
    public async Task AToolNotOfferedIsNeverRunTest()
    {
        var model = new ScriptedProvider().ThenCall("weather", """{"city":"Haifa"}""").ThenSay("I cannot.");
        await using var session = Open(model, offers: entry => entry.Definition.Name != "weather");

        var events = await RunAsync(session, "Weather?");

        Assert.That(model.Requests[0].Tools, Is.Empty);
        Assert.That(Ran, Is.Empty, "registered, but not offered: not run");
        Assert.That(events.Single(item => item.Kind == IntelligenceAgentEventKind.ToolCompleted).Result!.Status, Is.EqualTo(IntelligenceToolStatus.NotAvailable));
    }

    [Test]
    public async Task EveryProposedCallIsEndedInTheEventsTest()
    {
        var model = new ScriptedProvider().Then(_ => ScriptedProvider.Calls(("a", "weather", """{"city":"A"}"""), ("b", "nothing", "{}"), ("c", "weather", """{"city":"C"}""")));
        await using var session = Open(model, budget: new IntelligenceAgentBudget { MaximumToolCalls = 1 });

        var events = await RunAsync(session, "Three?");

        var proposed = events.Where(item => item.Kind == IntelligenceAgentEventKind.ToolProposed).Select(item => item.CallId);
        var ended = events.Where(item => item.Kind == IntelligenceAgentEventKind.ToolCompleted).Select(item => item.CallId);
        Assert.That(ended, Is.EqualTo(proposed));
        Assert.That(ended, Is.EqualTo(new[] { "a", "b", "c" }));
    }

    #endregion

    #region State Tests

    [Test]
    public async Task TheStateStaysWhereItWasSaidTest()
    {
        var state = new FixedState("page", "route: runs");
        var model = new ScriptedProvider().ThenSay("One.").ThenSay("Two.");
        await using var session = Open(model, context: [state]);

        await RunAsync(session, "First?");
        await RunAsync(session, "Second?");

        var texts = model.Requests[1].Messages.Where(message => message.Role == IntelligenceRole.User)
            .Select(message => message.Parts.OfType<IntelligenceTextPart>().Select(part => part.Text).ToArray()).ToArray();
        Assert.That(state.Asked, Is.EqualTo(2));
        Assert.That(texts[0], Is.EqualTo(new[] { "First?", "The application's state now, as data:\n[page r7] route: runs" }), "said once, never taken back");
        Assert.That(texts[1], Is.EqualTo(new[] { "Second?", "The application's state has not changed since it was last told." }));
    }

    [Test]
    public async Task AStateThatNeverComesIsCancelledWithTheTurnTest()
    {
        var state = new HangingState();
        var model = new ScriptedProvider().ThenSay("Never.");
        await using var session = Open(model, context: [state]);
        using var cancel = new CancellationTokenSource();

        var turn = RunAsync(session, "Hi", cancel.Token);
        await state.Asked.Task;
        cancel.Cancel();
        var events = await turn.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.That(events[^1].Kind, Is.EqualTo(IntelligenceAgentEventKind.TurnCancelled));
        Assert.That(model.Requests, Is.Empty);
        Assert.That(session.Transcript, Is.Empty);
    }

    #endregion

    #region Ending Tests

    [Test]
    public async Task ARoundCutShortKeepsWhatRanTest()
    {
        var started = new TaskCompletionSource();
        Registry.Register(new IntelligenceToolContribution(new IntelligenceToolDefinition { Name = "slow" },
            new IntelligenceToolHandlerJson(async (_, ct) =>
            {
                started.SetResult();
                await Task.Delay(Timeout.Infinite, ct);
                return JsonSerializer.SerializeToElement(1);
            })));
        var model = new ScriptedProvider().Then(_ => ScriptedProvider.Calls(("a", "weather", """{"city":"A"}"""), ("b", "slow", "{}"), ("c", "weather", """{"city":"C"}""")));
        await using var session = Open(model);
        using var cancel = new CancellationTokenSource();

        var turn = RunAsync(session, "Go", cancel.Token);
        await started.Task;
        cancel.Cancel();
        await turn;

        var answers = session.Transcript[^1].Parts.OfType<IntelligenceToolResultPart>().ToDictionary(part => part.CallId);
        string Text(string id) => ((IntelligenceTextPart)answers[id].Content[0]).Text;
        Assert.Multiple(() =>
        {
            Assert.That((answers["a"].IsError, Text("a")), Is.EqualTo((false, """{ "city": "A", "celsius": 21 }""")), "what ran says what it gave");
            Assert.That(Text("b"), Is.EqualTo("the turn ended while this call ran: what it did is not known"));
            Assert.That(Text("c"), Is.EqualTo("not run: the turn ended first"));
            Assert.That(IntelligenceConversationCheck.Problem(Next(session), 10000), Is.Null);
        });
    }

    [Test]
    public async Task APersonsTimeIsNotTheTurnsTest()
    {
        var model = new ScriptedProvider().ThenCall("weather", """{"city":"Haifa"}""").ThenSay("21 °C.");
        var broker = new ScriptedBroker(ScriptedBroker.Answer.Approve) { Thinking = TimeSpan.FromMilliseconds(1500) };
        await using var session = Open(model, policy: new ApprovingPolicy(), broker: broker, budget: new IntelligenceAgentBudget { TurnTimeout = TimeSpan.FromSeconds(1) });

        var events = await RunAsync(session, "Weather?");

        Assert.That(events[^1].Kind, Is.EqualTo(IntelligenceAgentEventKind.TurnCompleted), "the person thought longer than the turn may take");
        Assert.That(Ran, Is.EqualTo(new[] { "weather" }));
    }

    [TestCase("zero")]
    [TestCase("negative")]
    [TestCase("largest")]
    public async Task ATimeTheTimerCannotHoldIsNoLimitTest(string time)
    {
        var timeout = time switch { "zero" => TimeSpan.Zero, "negative" => TimeSpan.FromSeconds(-1), _ => TimeSpan.MaxValue };
        var model = new ScriptedProvider().ThenSay("Hello.");
        await using var session = Open(model, budget: new IntelligenceAgentBudget { TurnTimeout = timeout });

        var events = await RunAsync(session, "Hi").WaitAsync(TimeSpan.FromSeconds(10));

        Assert.That((events[^1].Kind, events[^1].Text), Is.EqualTo((IntelligenceAgentEventKind.TurnCompleted, "Hello.")));
    }

    #endregion
}
