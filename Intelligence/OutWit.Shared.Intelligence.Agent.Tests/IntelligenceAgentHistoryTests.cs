using OutWit.Shared.Intelligence.Agent.Model;
using OutWit.Shared.Intelligence.Agent.Tests.Fakes;
using OutWit.Shared.Intelligence.Providers.Exceptions;
using OutWit.Shared.Intelligence.Providers.Model;
using OutWit.Shared.Intelligence.Tools.Model;

namespace OutWit.Shared.Intelligence.Agent.Tests;

/// <summary>
/// The history is only ever added to: every request of a session begins with what the one before it held (the
/// instructions, the tools, the messages), so a model that holds its thinking to what came before it takes the
/// conversation back; the application's state stays where it was said, and only what is new of it is said again.
/// </summary>
[TestFixture]
public sealed class IntelligenceAgentHistoryTests : IntelligenceAgentTestsBase
{
    #region Constants

    private const string CITY = """{"city":"Haifa"}""";

    #endregion

    #region Prefix Tests

    [Test]
    public async Task EveryRequestBeginsWithTheOneBeforeItTest()
    {
        Register("alarms", _ => """{ "count": 0 }""");
        var page = new ChangingState("page") { Text = "route: runs", Revision = 1 };
        var model = new ScriptedProvider()
            .Then(_ => Thinking("one", ScriptedProvider.Calls(("a", "weather", CITY)))).ThenSay("21 °C.")
            .Then(_ => Thinking("two", ScriptedProvider.Calls(("b", "alarms", "{}")))).ThenSay("None.")
            .ThenSay("Nothing more.");
        await using var session = Open(model, context: [page, new FixedState("window", "maximized")]);

        await RunAsync(session, "Weather?");
        page.Text = "route: settings";
        page.Revision = 2;
        await RunAsync(session, "Alarms?");

        // What comes and goes in the application changes nothing of what was said.
        using var late = Lease("late");
        page.IsFailing = true;
        await RunAsync(session, "Anything else?");

        Assert.That(model.Requests, Has.Count.EqualTo(5));
        for (var index = 1; index < model.Requests.Count; index++)
        {
            var (before, now) = (model.Requests[index - 1], model.Requests[index]);
            Assert.Multiple(() =>
            {
                Assert.That(now.Instructions, Is.EqualTo(before.Instructions));
                Assert.That(now.Tools.Select(tool => tool.Name), Is.EqualTo(new[] { "alarms", "weather" }), "in the order of their names, the late one not among them");
                Assert.That(now.Tools.Zip(before.Tools).All(pair => pair.First.Is(pair.Second)), Is.True);
                Assert.That(now.Messages, Has.Count.GreaterThan(before.Messages.Count));
                Assert.That(before.Messages.Zip(now.Messages).All(pair => pair.First.Is(pair.Second)), Is.True, $"request {index + 1} begins with request {index}");
            });
        }
    }

    [Test]
    public async Task TheToolsStayThoseOfTheOpeningTest()
    {
        var isHidden = false;
        var lease = Lease("notes");
        var model = new ScriptedProvider().ThenSay("Hello.").ThenCall("notes", "{}").ThenCall("weather", CITY).ThenSay("Neither.");
        await using var session = Open(model, offers: entry => !isHidden || entry.Name != "weather");
        await RunAsync(session, "Hi");

        isHidden = true;
        lease.Dispose();
        var events = await RunAsync(session, "Notes and weather?");

        var results = events.Where(item => item.Kind == IntelligenceAgentEventKind.ToolCompleted).Select(item => item.Result!).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(model.Requests.Select(request => request.Tools.Count), Is.All.EqualTo(2), "still offered: the list of a session does not change");
            Assert.That(results.Select(result => result.Status), Is.All.EqualTo(IntelligenceToolStatus.NotAvailable));
            Assert.That(results[0].Message, Is.EqualTo("the tool 'notes' is no longer here"));
            Assert.That(results[1].Message, Is.EqualTo("the tool 'weather' cannot be used at the moment"));
            Assert.That(Ran, Is.Empty);
        });
    }

    #endregion

    #region State Tests

    [Test]
    public async Task OnlyWhatIsNewOfTheStateIsSaidAgainTest()
    {
        var page = new ChangingState("page") { Text = "route: runs", Revision = 1 };
        var filter = new ChangingState("filter") { Text = "today", Revision = 1 };
        var model = new ScriptedProvider().ThenSay("Answer 1.").ThenSay("Answer 2.").ThenSay("Answer 3.").ThenSay("Answer 4.").ThenSay("Answer 5.");
        await using var session = Open(model, context: [page, filter]);

        await RunAsync(session, "One");
        await RunAsync(session, "Two");
        page.Text = "route: settings";
        page.Revision = 2;
        await RunAsync(session, "Three");
        filter.Text = null;
        await RunAsync(session, "Four");
        await RunAsync(session, "Five");

        var said = session.Transcript.Where(message => message.Role == IntelligenceRole.User)
            .Select(message => message.Parts.OfType<IntelligenceTextPart>().Single(part => part.IsContext).Text).ToArray();
        Assert.That(said, Is.EqualTo(new[]
        {
            "The application's state now, as data:\n[page r1] route: runs\n[filter r1] today",
            "The application's state has not changed since it was last told.",
            "The application's state now, as data:\n[page r2] route: settings\n[filter r1] unchanged",
            "The application's state now, as data:\n[page r2] unchanged\n[filter] not known now",
            "The application's state has not changed since it was last told."
        }));
    }

    [Test]
    public async Task ATextThatChangedIsSaidWhateverItsRevisionTest()
    {
        var page = new ChangingState("page") { Text = "route: runs" };
        var model = new ScriptedProvider().ThenSay("Answer 1.").ThenSay("Answer 2.");
        await using var session = Open(model, context: [page]);

        await RunAsync(session, "One");
        page.Text = "route: settings";
        await RunAsync(session, "Two");

        Assert.That(State(model.Requests[1]), Does.Contain("route: settings"), "a provider that forgot to count its change is told of rightly");
    }

    [Test]
    public async Task AStateToldInATurnNeverAnsweredIsToldAgainTest()
    {
        var page = new ChangingState("page") { Text = "route: runs" };
        var model = new ScriptedProvider { Failure = new IntelligenceTransportException("test", IntelligenceTransportErrorCode.Network) }.ThenSay("Answer 1.");
        await using var session = Open(model, context: [page]);

        await RunAsync(session, "One");
        model.Failure = null;
        await RunAsync(session, "Again");

        Assert.That(State(model.Requests[1]), Does.Contain("route: runs"), "the model never read it: that turn left nothing");
    }

    [Test]
    public async Task AStateTheLimitLeftNoRoomForIsToldWhenThereIsTest()
    {
        var page = new ChangingState("page") { Text = new string('p', 40) };
        var filter = new ChangingState("filter") { Text = "today" };
        var model = new ScriptedProvider().ThenSay("Answer 1.").ThenSay("Answer 2.");
        await using var session = Open(model, context: [page, filter], budget: new IntelligenceAgentBudget { MaximumContextCharacters = 40 });

        await RunAsync(session, "One");
        await RunAsync(session, "Two");

        Assert.Multiple(() =>
        {
            Assert.That(State(model.Requests[0]), Does.Contain("(cut: 10 more characters)").And.Contain("(cut: 5 more characters)"));
            Assert.That(State(model.Requests[1]), Does.EndWith("[page r0] unchanged\n[filter r0] today"));
        });
    }

    #endregion

    #region Continuation Tests

    [Test]
    public async Task ReasoningTheServiceDroppedIsLetGoTest()
    {
        var model = new ScriptedProvider()
            .Then(_ => Thinking("one", Said("Answer 1.")))
            .Then(_ =>
            {
                var response = Thinking("two", ScriptedProvider.Calls(("a", "weather", CITY)));
                response.IsContinuationDropped = true;
                return response;
            })
            .ThenSay("Answer 3.");
        await using var session = Open(model);

        await RunAsync(session, "One");
        await RunAsync(session, "Two");

        Assert.Multiple(() =>
        {
            Assert.That(Kept(model.Requests[1].Messages), Is.EqualTo(new[] { "one" }));
            Assert.That(Kept(model.Requests[2].Messages), Is.EqualTo(new[] { "two" }), "what came before the refused request goes, the answer's own stays");
            Assert.That(Kept(session.Transcript), Is.EqualTo(new[] { "two" }));
            Assert.That(session.Transcript.Select(message => message.Words), Is.EqualTo(new[] { "One", "Answer 1.", "Two", "", "", "Answer 3." }), "the words stay");
        });
    }

    #endregion

    #region Tools

    private IDisposable Lease(string name)
    {
        return Registry.Register(new IntelligenceToolContribution(
            new IntelligenceToolDefinition { Owner = "test", Name = name, Description = $"The {name}.", InputSchema = """{ "type": "object" }""" },
            new Tools.IntelligenceToolHandlerJson((arguments, _) => Task.FromResult(arguments))));
    }

    private static IntelligenceConversationResponse Said(string text)
    {
        return new IntelligenceConversationResponse
        {
            Message = new IntelligenceMessage { Role = IntelligenceRole.Assistant, Parts = [new IntelligenceTextPart(text)] }, Stop = IntelligenceConversationStopKind.Complete
        };
    }

    private static IntelligenceConversationResponse Thinking(string continuation, IntelligenceConversationResponse response)
    {
        response.Message.Continuation = continuation;
        response.Message.ContinuationProvider = "scripted";
        return response;
    }

    private static string State(IntelligenceConversationRequest request)
    {
        return request.Messages.Last(message => message.Role == IntelligenceRole.User).Parts.OfType<IntelligenceTextPart>().Single(part => part.IsContext).Text;
    }

    private static string[] Kept(IReadOnlyList<IntelligenceMessage> messages)
    {
        return messages.Select(message => message.Continuation).OfType<string>().ToArray();
    }

    #endregion
}
