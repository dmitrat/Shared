using OutWit.Shared.Intelligence.Agent.Interfaces;
using OutWit.Shared.Intelligence.Agent.Model;
using OutWit.Shared.Intelligence.Agent.Tests.Fakes;
using OutWit.Shared.Intelligence.Providers.Exceptions;
using OutWit.Shared.Intelligence.Providers.Model;
using OutWit.Shared.Intelligence.Providers.Utils;

namespace OutWit.Shared.Intelligence.Agent.Tests;

/// <summary>
/// A conversation that outlives its session: each turn hands out what it added, the host keeps it, and a session opened
/// with it asks the model what the first one would have asked. What the new model cannot be given is said in its place,
/// and stays in the history.
/// </summary>
[TestFixture]
public sealed class IntelligenceAgentRestoreTests : IntelligenceAgentTestsBase
{
    #region Constants

    private const string CITY = """{"city":"Haifa"}""";

    #endregion

    #region Restore Tests

    [Test]
    public async Task AConversationGoesOnAsIfItHadNotStoppedTest()
    {
        var kept = new List<string>();
        await using var session = Open(Model(), context: State("route: runs"));
        foreach (var words in new[] { "Weather?", "And there?" })
            kept.Add(IntelligenceMessageJson.Write((await RunAsync(session, words))[^1].Messages));

        var history = kept.SelectMany(text => IntelligenceMessageJson.Read(text)).ToList();
        var model = new ScriptedProvider().ThenSay("Nothing more.");
        await using var opened = Open(model, history, session.Id, State("route: runs"));
        await RunAsync(opened, "Anything else?");

        // The same turn in the session that never stopped.
        await RunAsync(session, "Anything else?");
        var expected = m_first.Requests[^1];
        Assert.Multiple(() =>
        {
            Assert.That(opened.Id, Is.EqualTo(session.Id));
            Assert.That(Told(model.Requests[0]), Is.EqualTo(Told(expected)), "the third turn's request is the one the first session sends");
            Assert.That(Told(model.Requests[0])[^1], Does.Contain("has not changed"), "the state told before the restart is not told again");
            Assert.That(model.Requests[0].Messages.Select(message => message.Continuation).OfType<string>(), Is.EqualTo(new[] { "one", "two" }));
        });
    }

    [Test]
    public async Task AStateThatChangedMeanwhileIsToldTest()
    {
        await using var session = Open(Model(), context: State("route: runs"));
        var history = (await RunAsync(session, "Weather?"))[^1].Messages;
        var model = new ScriptedProvider().ThenSay("Answer 1.");
        await using var opened = Open(model, history, context: State("route: settings"));

        await RunAsync(opened, "And now?");

        Assert.That(Told(model.Requests[0])[^1], Does.Contain("route: settings"));
    }

    [Test]
    public async Task AHistoryCutShortTellsTheStateAnewTest()
    {
        await using var session = Open(Model(), context: State("route: runs"));
        await RunAsync(session, "Weather?");
        var second = (await RunAsync(session, "And there?"))[^1].Messages;
        var model = new ScriptedProvider().ThenSay("Answer 1.");
        await using var opened = Open(model, second, context: State("route: runs"));

        await RunAsync(opened, "And now?");

        Assert.That(Told(model.Requests[0])[^1], Does.Contain("route: runs"), "the message that told it is not among those kept");
    }

    [Test]
    public async Task EachTurnHandsOutWhatItAddedTest()
    {
        var model = new ScriptedProvider().ThenCall("weather", CITY).ThenSay("21 °C.")
            .Then(_ => throw new IntelligenceTransportException("test", IntelligenceTransportErrorCode.Network))
            .ThenCall("weather", CITY).ThenCall("weather", """{"city":"Acre"}""");
        await using var session = Open(model, budget: new IntelligenceAgentBudget { MaximumModelRounds = 2 });

        var answered = (await RunAsync(session, "Weather?"))[^1];
        var unanswered = (await RunAsync(session, "Lost?"))[^1];
        var failed = (await RunAsync(session, "On and on?"))[^1];

        Assert.Multiple(() =>
        {
            Assert.That(answered.Messages.Select(message => message.Role),
                Is.EqualTo(new[] { IntelligenceRole.User, IntelligenceRole.Assistant, IntelligenceRole.Tool, IntelligenceRole.Assistant }));
            Assert.That(unanswered.Messages, Is.Empty, "a turn the model never answered left nothing");
            Assert.That(failed.Messages, Has.Count.EqualTo(5), "a turn that failed after an answer left what it holds");
            Assert.That(answered.Messages.Concat(failed.Messages).Zip(session.Transcript).All(pair => pair.First.Is(pair.Second)), Is.True);
            Assert.That(answered.Messages.Count + failed.Messages.Count, Is.EqualTo(session.Transcript.Count));
        });
    }

    [Test]
    public void AHistoryNotWellFormedIsRefusedAtTheOpeningTest()
    {
        IntelligenceMessage[] history = [IntelligenceMessage.User("Weather?"), ScriptedProvider.Calls(("a", "weather", CITY)).Message];

        Assert.That(() => Open(new ScriptedProvider(), history), Throws.ArgumentException.With.Message.Contains("the conversation leaves the call 'a' unanswered"));
    }

    #endregion

    #region Another Model Tests

    [TestCase(IntelligenceCapabilityState.Unsupported, IntelligenceCapabilityState.Unsupported, 0)]
    [TestCase(IntelligenceCapabilityState.Supported, IntelligenceCapabilityState.Unsupported, 1)]
    [TestCase(IntelligenceCapabilityState.Supported, IntelligenceCapabilityState.Supported, 2)]
    [TestCase(IntelligenceCapabilityState.Unknown, IntelligenceCapabilityState.Unknown, 2)]
    public async Task WhatTheModelCannotBeGivenIsSaidInItsPlaceTest(IntelligenceCapabilityState vision, IntelligenceCapabilityState results, int images)
    {
        IntelligenceMessage[] history =
        [
            new IntelligenceMessage { Role = IntelligenceRole.User, Parts = [new IntelligenceImagePart("image/png", [1]), new IntelligenceTextPart("What is it?"), new IntelligenceUnreadPart("audio", "{}")] },
            ScriptedProvider.Calls(("a", "weather", CITY)).Message,
            IntelligenceMessage.Tools(new IntelligenceToolResultPart("a", [new IntelligenceTextPart("21"), new IntelligenceImagePart("image/png", [2])])),
            new IntelligenceMessage { Role = IntelligenceRole.Assistant, Parts = [new IntelligenceTextPart("A sun.")] }
        ];
        var model = new ScriptedProvider { Capabilities = IntelligenceCapabilities.Known((IntelligenceCapability.VisionInput, vision), (IntelligenceCapability.ImageToolResults, results)) }
            .ThenSay("Answer 1.").ThenSay("Answer 2.");
        await using var session = Open(model, history);

        await RunAsync(session, "Sure?");
        await RunAsync(session, "Quite?");

        var told = string.Join("\n", Told(model.Requests[0]));
        Assert.Multiple(() =>
        {
            Assert.That(Images(model.Requests[0].Messages), Is.EqualTo(images));
            Assert.That(told.Split("[image not shown to this model]"), Has.Length.EqualTo(3 - images));
            Assert.That(told, Does.Contain("[a part this version of the application could not read]"));
            Assert.That(Told(model.Requests[1]).Take(5), Is.EqualTo(Told(model.Requests[0]).Take(5)), "and said the same way every time");
            Assert.That(Images(session.Transcript), Is.EqualTo(2), "the history keeps them");
            Assert.That(session.Transcript[0].Parts[2], Is.InstanceOf<IntelligenceUnreadPart>());
        });
    }

    #endregion

    #region Tools

    private ScriptedProvider m_first = null!;

    private ScriptedProvider Model()
    {
        var model = new ScriptedProvider()
            .Then(_ => Thinking("one", ScriptedProvider.Calls(("a", "weather", CITY)))).ThenSay("21 °C.")
            .Then(_ => Thinking("two", ScriptedProvider.Calls(("b", "weather", """{"city":"Acre"}""")))).ThenSay("The same.")
            .ThenSay("Nothing more.");
        m_first = model;
        return model;
    }

    private IIntelligenceAgentSession Open(ScriptedProvider model, IReadOnlyList<IntelligenceMessage> history, string? id = null, IReadOnlyList<IIntelligenceContextProvider>? context = null)
    {
        return Runtime().OpenSession(new IntelligenceAgentSessionOptions
        {
            Provider = model, Instructions = "You operate a weather application.", History = history, SessionId = id, Context = context ?? []
        });
    }

    private static IReadOnlyList<IIntelligenceContextProvider> State(string page)
    {
        return [new ChangingState("page") { Text = page, Revision = 1 }, new FixedState("window", "maximized")];
    }

    private static IntelligenceConversationResponse Thinking(string continuation, IntelligenceConversationResponse response)
    {
        response.Message.Continuation = continuation;
        response.Message.ContinuationProvider = "scripted";
        return response;
    }

    // What the model is sent of each message; a message's id is the host's, and no provider sends it.
    private static string[] Told(IntelligenceConversationRequest request)
    {
        return request.Messages.Select(message =>
        {
            var said = message.Clone();
            said.Id = "id";
            return IntelligenceMessageJson.Write([said]);
        }).ToArray();
    }

    private static int Images(IReadOnlyList<IntelligenceMessage> messages)
    {
        return messages.SelectMany(message => message.Parts).Sum(part => part is IntelligenceImagePart ? 1 : (part as IntelligenceToolResultPart)?.Content.OfType<IntelligenceImagePart>().Count() ?? 0);
    }

    #endregion
}
