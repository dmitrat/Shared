using System.Text.Json;
using OutWit.Shared.Intelligence.Agent.Interfaces;
using OutWit.Shared.Intelligence.Agent.Model;
using OutWit.Shared.Intelligence.Agent.Tests.Fakes;
using OutWit.Shared.Intelligence.Tools;
using OutWit.Shared.Intelligence.Tools.Model;

namespace OutWit.Shared.Intelligence.Agent.Tests;

/// <summary>
/// A tool that takes long by its own word: its call spends its own limit and not the turn's time, one stopped at the limit
/// is told to the model and the turn goes on, and one that heeds nothing holds the turn no longer than the turn's budget.
/// </summary>
[TestFixture]
public class IntelligenceAgentLongToolTests : IntelligenceAgentTestsBase
{
    #region Tests

    [Test]
    public async Task ALongCallDoesNotSpendTheTurnsTimeTest()
    {
        Analyse(TimeSpan.FromSeconds(30), ct => Task.Delay(TimeSpan.FromMilliseconds(1200), ct));
        await using var session = Session(new ScriptedProvider().ThenCall("analyse", "{}").ThenSay("Done."), TimeSpan.FromMilliseconds(600));

        var events = await RunAsync(session, "Analyse the record");

        Assert.That(events[^1].Kind, Is.EqualTo(IntelligenceAgentEventKind.TurnCompleted), events[^1].Text);
    }

    [Test]
    public async Task TheSameCallWithoutALimitSpendsItTest()
    {
        Analyse(null, ct => Task.Delay(TimeSpan.FromMilliseconds(1200), ct));
        await using var session = Session(new ScriptedProvider().ThenCall("analyse", "{}").ThenSay("Done."), TimeSpan.FromMilliseconds(600));

        var events = await RunAsync(session, "Analyse the record");

        Assert.That(events[^1].Ending, Is.EqualTo(IntelligenceTurnEnding.TimeSpent));
    }

    [Test]
    public async Task ACallStoppedAtItsLimitIsToldToTheModelTest()
    {
        Analyse(TimeSpan.FromMilliseconds(200), ct => Task.Delay(Timeout.InfiniteTimeSpan, ct));
        var model = new ScriptedProvider().ThenCall("analyse", "{}").ThenSay("It took too long.");
        await using var session = Session(model, TimeSpan.FromSeconds(30));

        var events = await RunAsync(session, "Analyse the record");

        Assert.That(events[^1].Kind, Is.EqualTo(IntelligenceAgentEventKind.TurnCompleted), events[^1].Text);
        Assert.That(events.Single(item => item.Kind == IntelligenceAgentEventKind.ToolCompleted).Result!.Code, Is.EqualTo(IntelligenceToolDispatcher.TIME_SPENT));
    }

    [Test]
    public async Task ACallThatHeedsNothingHoldsTheTurnNoLongerThanItsBudgetTest()
    {
        var release = new TaskCompletionSource();
        Analyse(TimeSpan.FromMilliseconds(200), _ => release.Task);
        await using var session = Session(new ScriptedProvider().ThenCall("analyse", "{}").ThenSay("Done."), TimeSpan.FromMilliseconds(500));

        var events = await RunAsync(session, "Analyse the record").WaitAsync(TimeSpan.FromSeconds(20));
        release.SetResult();

        Assert.That(events[^1].Ending, Is.EqualTo(IntelligenceTurnEnding.TimeSpent));
        Assert.That(events.Single(item => item.Kind == IntelligenceAgentEventKind.ToolCompleted).Result!.Code, Is.EqualTo(IntelligenceAgentToolCode.CUT_WHILE_RUNNING));
    }

    [Test]
    public async Task AfterALongCallTheTurnsTimeGoesOnTest()
    {
        Analyse(TimeSpan.FromSeconds(30), ct => Task.Delay(TimeSpan.FromMilliseconds(300), ct));
        var model = new ScriptedProvider().ThenCall("analyse", "{}").Then(_ =>
        {
            Thread.Sleep(1500);
            return ScriptedProvider.Calls(("call_x", "analyse", "{}"));
        });
        await using var session = Session(model, TimeSpan.FromMilliseconds(700));

        var events = await RunAsync(session, "Analyse the record");

        Assert.That(events[^1].Ending, Is.EqualTo(IntelligenceTurnEnding.TimeSpent));
    }

    [Test]
    public async Task ALongCallIsCancelledWithTheTurnTest()
    {
        Analyse(TimeSpan.FromMinutes(30), ct => Task.Delay(Timeout.InfiniteTimeSpan, ct));
        await using var session = Session(new ScriptedProvider().ThenCall("analyse", "{}").ThenSay("Done."), TimeSpan.FromSeconds(30));

        var events = new List<IntelligenceAgentEvent>();
        await foreach (var item in session.RunTurnAsync(new IntelligenceUserTurn("Analyse the record")))
        {
            events.Add(item);
            if (item.Kind == IntelligenceAgentEventKind.ToolStarted)
                session.Cancel();
        }

        Assert.That(events[^1].Kind, Is.EqualTo(IntelligenceAgentEventKind.TurnCancelled));
    }

    #endregion

    #region Tools

    private void Analyse(TimeSpan? limit, Func<CancellationToken, Task> work)
    {
        Registry.Register(new IntelligenceToolContribution(
            new IntelligenceToolDefinition { Owner = "test", Name = "analyse", Description = "Analyses the record.", MaximumTime = limit },
            new IntelligenceToolHandlerJson(async (_, ct) =>
            {
                await work(ct);
                return JsonSerializer.SerializeToElement(new { events = 3 });
            })));
    }

    private IIntelligenceAgentSession Session(ScriptedProvider model, TimeSpan time)
    {
        return Open(model, budget: new IntelligenceAgentBudget { TurnTimeout = time });
    }

    #endregion
}
