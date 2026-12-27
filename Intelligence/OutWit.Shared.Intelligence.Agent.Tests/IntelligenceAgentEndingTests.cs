using OutWit.Shared.Intelligence.Agent.Interfaces;
using OutWit.Shared.Intelligence.Agent.Model;
using OutWit.Shared.Intelligence.Agent.Tests.Fakes;
using OutWit.Shared.Intelligence.Providers.Exceptions;
using OutWit.Shared.Intelligence.Providers.Model;
using OutWit.Shared.Intelligence.Tools;
using OutWit.Shared.Intelligence.Tools.Model;

namespace OutWit.Shared.Intelligence.Agent.Tests;

/// <summary>
/// A turn's end as a code a host can say in any language, whatever ended it, and a refused call's code likewise: no one
/// has to read the English words.
/// </summary>
[TestFixture]
public sealed class IntelligenceAgentEndingTests : IntelligenceAgentTestsBase
{
    #region Constants

    private const string CITY = """{"city":"Haifa"}""";

    #endregion

    #region Service Tests

    [TestCase(IntelligenceTransportErrorCode.AccessDenied, 401, false, IntelligenceTurnEnding.KeyRefused)]
    [TestCase(IntelligenceTransportErrorCode.NotConfigured, null, false, IntelligenceTurnEnding.KeyRefused)]
    [TestCase(IntelligenceTransportErrorCode.Throttled, 429, false, IntelligenceTurnEnding.LimitReached)]
    [TestCase(IntelligenceTransportErrorCode.Rejected, 402, false, IntelligenceTurnEnding.LimitReached)]
    [TestCase(IntelligenceTransportErrorCode.Rejected, 400, true, IntelligenceTurnEnding.ContextFull)]
    [TestCase(IntelligenceTransportErrorCode.Rejected, 404, false, IntelligenceTurnEnding.Failed)]
    [TestCase(IntelligenceTransportErrorCode.Unavailable, 529, false, IntelligenceTurnEnding.Unreachable)]
    [TestCase(IntelligenceTransportErrorCode.Network, null, false, IntelligenceTurnEnding.Unreachable)]
    [TestCase(IntelligenceTransportErrorCode.Timeout, null, false, IntelligenceTurnEnding.Unreachable)]
    public async Task AServiceThatGaveNoAnswerSaysWhyTest(IntelligenceTransportErrorCode code, int? status, bool isFull, IntelligenceTurnEnding expected)
    {
        var wait = TimeSpan.FromMinutes(40);
        var model = new ScriptedProvider { Failure = new IntelligenceTransportException("test", code, status, wait, isFull) };
        await using var session = Open(model);

        var last = (await RunAsync(session, "Weather?"))[^1];

        Assert.That((last.Kind, last.Ending, last.TransportError, last.RetryAfter), Is.EqualTo((IntelligenceAgentEventKind.TurnFailed, expected, code, wait)));
    }

    [Test]
    public async Task AnAnswerNotReadAndACapabilityMissingSaySoTest()
    {
        var model = new ScriptedProvider { Failure = new IntelligenceEnvelopeException("test") };
        await using var session = Open(model);
        var unread = (await RunAsync(session, "Weather?"))[^1];
        model.Failure = new IntelligenceCapabilityException("test", IntelligenceCapability.VisionInput);
        var missing = (await RunAsync(session, "Weather?"))[^1];
        model.Failure = new InvalidOperationException("a fault of the provider");
        var fault = (await RunAsync(session, "Weather?"))[^1];

        Assert.That((unread.Ending, unread.Capability), Is.EqualTo((IntelligenceTurnEnding.Unreadable, (IntelligenceCapability?)null)));
        Assert.That((missing.Ending, missing.Capability), Is.EqualTo((IntelligenceTurnEnding.CapabilityMissing, IntelligenceCapability.VisionInput)));
        Assert.That((fault.Ending, fault.Text), Is.EqualTo((IntelligenceTurnEnding.Failed, "the turn failed")));
    }

    #endregion

    #region Loading Tests

    [Test]
    public async Task TheClockStandsWhileTheModelLoadsTest()
    {
        var budget = new IntelligenceAgentBudget { TurnTimeout = TimeSpan.FromMilliseconds(250) };
        await using var session = Open(new ScriptedProvider { Loads = TimeSpan.FromMilliseconds(600) }.ThenSay("21 °C."), budget: budget);
        await using var slow = Open(new ScriptedProvider { Loads = TimeSpan.FromMilliseconds(50), Delay = TimeSpan.FromSeconds(30) }, budget: budget);

        var events = await RunAsync(session, "Weather?");
        var late = await RunAsync(slow, "Weather?");

        Assert.That(events.Count(item => item.Kind == IntelligenceAgentEventKind.ModelLoading), Is.EqualTo(1));
        Assert.That(events[^1].Text, Is.EqualTo("21 °C."), "the time the server took to load it is not the turn's");
        Assert.That(late[^1].Ending, Is.EqualTo(IntelligenceTurnEnding.TimeSpent), "once it is loaded, the clock goes on");
    }

    [Test]
    public async Task ATurnIsCancelledWhileTheModelLoadsTest()
    {
        using var cancelled = new CancellationTokenSource(50);
        await using var session = Open(new ScriptedProvider { Loads = TimeSpan.FromSeconds(30) }.ThenSay("21 °C."));

        Assert.That((await RunAsync(session, "Weather?", cancelled.Token))[^1].Ending, Is.EqualTo(IntelligenceTurnEnding.Cancelled));
    }

    [Test]
    public async Task AModelTheServiceDoesNotHaveIsSaidToBeMissingTest()
    {
        await using var session = Open(new ScriptedProvider { Failure = new IntelligenceTransportException("test", IntelligenceTransportErrorCode.Rejected, 404, null, false, true) });

        var last = (await RunAsync(session, "Weather?"))[^1];

        Assert.That((last.Ending, last.Text), Is.EqualTo((IntelligenceTurnEnding.ModelMissing, "the service does not have the model")));
    }

    #endregion

    #region Answer Tests

    [TestCase("Yes.", IntelligenceConversationStopKind.Complete, IntelligenceTurnEnding.Completed)]
    [TestCase("", IntelligenceConversationStopKind.Complete, IntelligenceTurnEnding.EmptyAnswer)]
    [TestCase("Yes, and", IntelligenceConversationStopKind.OutputLimit, IntelligenceTurnEnding.OutputLimit)]
    [TestCase("", IntelligenceConversationStopKind.Refused, IntelligenceTurnEnding.Declined)]
    [TestCase("Yes, and", IntelligenceConversationStopKind.Incomplete, IntelligenceTurnEnding.CutOff)]
    [TestCase("Yes, and", IntelligenceConversationStopKind.ContextFull, IntelligenceTurnEnding.ContextFull)]
    public async Task AnAnswerSaysHowItEndedTest(string text, IntelligenceConversationStopKind stop, IntelligenceTurnEnding expected)
    {
        var model = new ScriptedProvider().Then(_ => new IntelligenceConversationResponse
        {
            Message = new IntelligenceMessage { Role = IntelligenceRole.Assistant, Parts = text.Length == 0 ? [] : [new IntelligenceTextPart(text)] }, Stop = stop
        });
        await using var session = Open(model);

        var last = (await RunAsync(session, "Weather?"))[^1];

        Assert.That((last.Ending, last.Kind == IntelligenceAgentEventKind.TurnCompleted), Is.EqualTo((expected, expected == IntelligenceTurnEnding.Completed)));
        Assert.That(last.Clone().Is(last), Is.True);
    }

    #endregion

    #region Budget Tests

    [Test]
    public async Task ABudgetSaysWhichOfItsLimitsIsSpentTest()
    {
        var rounds = await LastAsync(new ScriptedProvider().ThenCall("weather", CITY), new IntelligenceAgentBudget { MaximumModelRounds = 1 });
        var calls = await LastAsync(new ScriptedProvider().ThenCall("weather", CITY), new IntelligenceAgentBudget { MaximumToolCalls = 0 });
        var repeats = await LastAsync(new ScriptedProvider().ThenCall("weather", CITY).ThenCall("weather", CITY), new IntelligenceAgentBudget { MaximumIdenticalCalls = 1 });
        var time = await LastAsync(new ScriptedProvider { Delay = TimeSpan.FromSeconds(30) }, new IntelligenceAgentBudget { TurnTimeout = TimeSpan.FromMilliseconds(50) });

        Assert.That(new[] { rounds.Ending, calls.Ending, repeats.Ending, time.Ending }, Is.EqualTo(new IntelligenceTurnEnding?[]
        {
            IntelligenceTurnEnding.ModelRoundsSpent, IntelligenceTurnEnding.ToolCallsSpent, IntelligenceTurnEnding.NoProgress, IntelligenceTurnEnding.TimeSpent
        }));
    }

    [Test]
    public async Task ACancelledTurnSaysSoTest()
    {
        using var cancelled = new CancellationTokenSource(50);
        await using var session = Open(new ScriptedProvider { Delay = TimeSpan.FromSeconds(30) });

        var last = (await RunAsync(session, "Weather?", cancelled.Token))[^1];

        Assert.That((last.Kind, last.Ending), Is.EqualTo((IntelligenceAgentEventKind.TurnCancelled, IntelligenceTurnEnding.Cancelled)));
    }

    #endregion

    #region Refusal Tests

    [Test]
    public async Task ACallNotRunSaysWhyInACodeTest()
    {
        var model = new ScriptedProvider()
            .Then(_ => ScriptedProvider.Calls(("a", "weather", CITY), ("b", "weather", CITY), ("c", "nothing", "{}"), ("d", "weather", "[1]"), ("e", "weather", """{"city":"Acre"}"""), ("f", "weather", "{}")));
        await using var session = Open(model, budget: new IntelligenceAgentBudget { MaximumIdenticalCalls = 1, MaximumToolCalls = 2 });

        var codes = (await RunAsync(session, "Weather?")).Where(item => item.Kind == IntelligenceAgentEventKind.ToolCompleted).Select(item => item.Result!.Code).ToArray();

        Assert.That(codes, Is.EqualTo(new[]
        {
            null, IntelligenceAgentToolCode.REPEATED, IntelligenceAgentToolCode.NOT_OFFERED, IntelligenceAgentToolCode.UNREADABLE_ARGUMENTS, null, IntelligenceAgentToolCode.CALL_LIMIT
        }));
    }

    [Test]
    public async Task ACallThePolicyOrThePersonRefusedSaysWhichTest()
    {
        var asked = Open(new ScriptedProvider().ThenCall("weather", CITY).ThenSay("No."), new ApprovingPolicy(), new ScriptedBroker(ScriptedBroker.Answer.Decline));
        var refused = Open(new ScriptedProvider().ThenCall("weather", CITY).ThenSay("No."), new DenyingPolicy());

        var person = (await RunAsync(asked, "Weather?")).Single(item => item.Kind == IntelligenceAgentEventKind.ToolCompleted).Result!;
        var policy = (await RunAsync(refused, "Weather?")).Single(item => item.Kind == IntelligenceAgentEventKind.ToolCompleted).Result!;

        Assert.That((person.Status, person.Code), Is.EqualTo((IntelligenceToolStatus.Refused, IntelligenceAgentToolCode.NOT_APPROVED)));
        Assert.That((policy.Status, policy.Code), Is.EqualTo((IntelligenceToolStatus.Refused, IntelligenceToolDispatcher.DENIED)));
    }

    #endregion

    #region Tools

    private async Task<IntelligenceAgentEvent> LastAsync(ScriptedProvider model, IntelligenceAgentBudget budget)
    {
        await using var session = Open(model, budget: budget);
        return (await RunAsync(session, "Weather?"))[^1];
    }

    #endregion
}
