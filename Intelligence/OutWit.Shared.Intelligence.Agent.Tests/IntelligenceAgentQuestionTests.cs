using System.Text.Json;
using OutWit.Shared.Intelligence.Agent.Interfaces;
using OutWit.Shared.Intelligence.Agent.Model;
using OutWit.Shared.Intelligence.Agent.Tests.Fakes;
using OutWit.Shared.Intelligence.Providers.Model;
using OutWit.Shared.Intelligence.Providers.Utils;
using OutWit.Shared.Intelligence.Tools;
using OutWit.Shared.Intelligence.Tools.Model;

namespace OutWit.Shared.Intelligence.Agent.Tests;

/// <summary>
/// The model's questions to the person: offered only with a broker, put as asked, answered as data while the turn's clock
/// stands, and never an approval. And a tool that asks the person itself, whose wait is theirs too.
/// </summary>
[TestFixture]
public class IntelligenceAgentQuestionTests : IntelligenceAgentTestsBase
{
    #region Constants

    private const string CHOICE = """
        {"question":"Какую запись открыть?","kind":"one","options":[{"id":"a","label":"Понедельник"},{"id":"b","label":"Вторник","description":"с событиями"}]}
        """;

    #endregion

    #region Offer Tests

    [Test]
    public async Task TheToolIsOfferedOnlyWithABrokerTest()
    {
        await using var silent = Open(new ScriptedProvider().ThenSay("Fine."), null);
        var asking = new ScriptedProvider().ThenSay("Fine.");
        await using var session = Open(asking, new ScriptedPerson(_ => null));

        await RunAsync(session, "Hello");

        Assert.That(asking.Requests[0].Tools.Select(tool => tool.Name), Is.EqualTo(new[] { "ask_person", "weather" }), "in the order of the names");
        var without = new ScriptedProvider().ThenCall("ask_person", CHOICE).ThenSay("Fine.");
        await using var other = Open(without, null);
        var events = await RunAsync(other, "Hello");
        Assert.That(without.Requests[0].Tools.Select(tool => tool.Name), Is.EqualTo(new[] { "weather" }));
        Assert.That(events.Single(item => item.Kind == IntelligenceAgentEventKind.ToolCompleted).Result!.Status, Is.EqualTo(IntelligenceToolStatus.NotAvailable));
    }

    [Test]
    public void AToolOfTheApplicationOfThatNameIsRefusedTest()
    {
        Register("ask_person", _ => "{}");

        Assert.That(() => Open(new ScriptedProvider(), new ScriptedPerson(_ => null)), Throws.ArgumentException.With.Message.Contains("ask_person"));
        Assert.That(() => Open(new ScriptedProvider(), null), Throws.Nothing, "without questions the name is the application's");
    }

    #endregion

    #region Answer Tests

    [Test]
    public async Task TheChoiceGoesBackToTheModelTest()
    {
        var model = new ScriptedProvider().ThenCall("ask_person", CHOICE, "q1").ThenSay("Opened.");
        var person = new ScriptedPerson(_ => new IntelligenceAnswer { OptionIds = ["b"] });
        await using var session = Open(model, person);

        var events = await RunAsync(session, "Open a record");

        var asked = person.Asked.Single();
        Assert.Multiple(() =>
        {
            Assert.That((asked.SessionId, asked.CallId, asked.Text, asked.Kind, asked.AllowsOwnWords), Is.EqualTo((session.Id, "q1", "Какую запись открыть?", IntelligenceQuestionKind.One, false)));
            Assert.That(asked.Options.Select(option => (option.Id, option.Label, option.Description)), Is.EqualTo(new[] { ("a", "Понедельник", (string?)null), ("b", "Вторник", "с событиями") }));
            Assert.That(Kinds(events).Where(kind => kind is not (IntelligenceAgentEventKind.TextDelta or IntelligenceAgentEventKind.ModelRequestStarted)), Is.EqualTo(new[]
            {
                IntelligenceAgentEventKind.TurnStarted, IntelligenceAgentEventKind.ToolProposed, IntelligenceAgentEventKind.QuestionAsked,
                IntelligenceAgentEventKind.QuestionAnswered, IntelligenceAgentEventKind.ToolCompleted, IntelligenceAgentEventKind.TurnCompleted
            }));
            Assert.That(events.Single(item => item.Kind == IntelligenceAgentEventKind.QuestionAsked).Question!.Is(asked), Is.True);
            Assert.That(events.Single(item => item.Kind == IntelligenceAgentEventKind.QuestionAnswered).Answer!.OptionIds, Is.EqualTo(new[] { "b" }));
            Assert.That(Answered(model), Is.EqualTo("""{"chosen":[{"id":"b","label":"Вторник"}]}"""), "in the person's own letters");
        });
    }

    [TestCase("""{"question":"Which?","kind":"many","options":[{"id":"a","label":"A"},{"id":"b","label":"B"}]}""", "", null, """{"chosen":[]}""")]
    [TestCase("""{"question":"Which?","kind":"many","options":[{"id":"a","label":"A"},{"id":"b","label":"B"}]}""", "b,a", null, """{"chosen":[{"id":"a","label":"A"},{"id":"b","label":"B"}]}""")]
    [TestCase("""{"question":"Attach the leads.","kind":"action"}""", "", null, """{"done":true}""")]
    [TestCase("""{"question":"Attach the leads.","kind":"action","own_words":true}""", "", "The cable is broken.", """{"words":"The cable is broken."}""")]
    [TestCase("""{"question":"Why?","kind":"one","own_words":true}""", "", "It hurt.", """{"words":"It hurt."}""")]
    public async Task EveryKindIsAnsweredTest(string arguments, string chosen, string? words, string told)
    {
        var model = new ScriptedProvider().ThenCall("ask_person", arguments).ThenSay("Good.");
        await using var session = Open(model, new ScriptedPerson(_ => new IntelligenceAnswer { OptionIds = chosen.Split(',', StringSplitOptions.RemoveEmptyEntries), Words = words }));

        await RunAsync(session, "Go on");

        Assert.That(Answered(model), Is.EqualTo(told));
    }

    [Test]
    public async Task NoAnswerIsSaidAndTheTurnGoesOnTest()
    {
        var model = new ScriptedProvider().ThenCall("ask_person", CHOICE).ThenSay("As you wish.");
        await using var session = Open(model, new ScriptedPerson(_ => null));

        var events = await RunAsync(session, "Open a record");

        var ended = events.Single(item => item.Kind == IntelligenceAgentEventKind.ToolCompleted).Result!;
        Assert.That((ended.Status, ended.Code), Is.EqualTo((IntelligenceToolStatus.Refused, IntelligenceAgentToolCode.NOT_ANSWERED)));
        Assert.That(events.Single(item => item.Kind == IntelligenceAgentEventKind.QuestionAnswered).Answer, Is.Null);
        Assert.That(events[^1].Kind, Is.EqualTo(IntelligenceAgentEventKind.TurnCompleted));
    }

    [TestCase("c", null)]
    [TestCase("a,b", null)]
    [TestCase("", null)]
    [TestCase("a", "and more")]
    public async Task AnAnswerTheQuestionDoesNotAllowIsTheApplicationsFaultTest(string chosen, string? words)
    {
        var model = new ScriptedProvider().ThenCall("ask_person", CHOICE).ThenSay("Hm.");
        await using var session = Open(model, new ScriptedPerson(_ => new IntelligenceAnswer { OptionIds = chosen.Split(',', StringSplitOptions.RemoveEmptyEntries), Words = words }));

        var events = await RunAsync(session, "Open a record");

        var ended = events.Single(item => item.Kind == IntelligenceAgentEventKind.ToolCompleted).Result!;
        Assert.That((ended.Status, ended.Code), Is.EqualTo((IntelligenceToolStatus.Failed, IntelligenceAgentToolCode.NOT_ASKED)));
    }

    [Test]
    public async Task ABrokerThatFailsCostsTheCallAndNotTheTurnTest()
    {
        var model = new ScriptedProvider().ThenCall("ask_person", CHOICE).ThenSay("Then I choose.");
        await using var session = Open(model, new ScriptedPerson(_ => throw new InvalidOperationException("no window")));

        var events = await RunAsync(session, "Open a record");

        Assert.That(events[^1].Kind, Is.EqualTo(IntelligenceAgentEventKind.TurnCompleted));
        Assert.That(Answered(model), Does.Not.Contain("no window"), "the host's fault is for its log");
        Assert.That(Kinds(events).Count(kind => kind == IntelligenceAgentEventKind.QuestionAnswered), Is.EqualTo(1), "a question shown is taken off");
    }

    [TestCase("""{"question":"Which?","kind":"one","options":[{"id":"a","label":"A"}]}""", "at least 2")]
    [TestCase("""{"question":"Which?","kind":"one","options":[{"id":"a","label":"A"},{"id":"a","label":"B"}]}""", "one id")]
    [TestCase("""{"question":" ","kind":"action"}""", "empty")]
    [TestCase("""{"question":"Which?","kind":"some"}""", "kind")]
    [TestCase("""{"kind":"action"}""", "question")]
    public async Task AQuestionThatAsksNothingIsNotPutTest(string arguments, string why)
    {
        var model = new ScriptedProvider().ThenCall("ask_person", arguments).ThenSay("Never mind.");
        var person = new ScriptedPerson(_ => new IntelligenceAnswer());
        await using var session = Open(model, person);

        await RunAsync(session, "Go on");

        Assert.That(person.Asked, Is.Empty);
        Assert.That(Answered(model), Does.StartWith("InvalidArguments").And.Contains(why));
    }

    #endregion

    #region Time Tests

    [Test]
    public async Task ThePersonsTimeToAnswerIsNotTheTurnsTest()
    {
        var model = new ScriptedProvider().ThenCall("ask_person", CHOICE).ThenSay("Opened.");
        var person = new ScriptedPerson(_ => new IntelligenceAnswer { OptionIds = ["a"] }) { Thinking = TimeSpan.FromMilliseconds(1200) };
        await using var session = Open(model, person, TimeSpan.FromMilliseconds(600));

        var events = await RunAsync(session, "Open a record");

        Assert.That(events[^1].Kind, Is.EqualTo(IntelligenceAgentEventKind.TurnCompleted), events[^1].Text);
    }

    [Test]
    public async Task AfterTheAnswerTheTurnsTimeGoesOnTest()
    {
        var model = new ScriptedProvider().ThenCall("ask_person", CHOICE).Then(_ =>
        {
            Thread.Sleep(1200);
            return ScriptedProvider.Calls(("call_x", "weather", """{"city":"Haifa"}"""));
        });
        await using var session = Open(model, new ScriptedPerson(_ => new IntelligenceAnswer { OptionIds = ["a"] }), TimeSpan.FromMilliseconds(600));

        var events = await RunAsync(session, "Open a record");

        Assert.That(events[^1].Ending, Is.EqualTo(IntelligenceTurnEnding.TimeSpent));
    }

    [Test]
    public async Task ATurnIsCancelledWhileThePersonIsAskedTest()
    {
        var model = new ScriptedProvider().ThenCall("ask_person", CHOICE).ThenSay("Opened.");
        await using var session = Open(model, new ScriptedPerson(_ => null) { Thinking = Timeout.InfiniteTimeSpan });

        var events = new List<IntelligenceAgentEvent>();
        await foreach (var item in session.RunTurnAsync(new IntelligenceUserTurn("Open a record")))
        {
            events.Add(item);
            if (item.Kind == IntelligenceAgentEventKind.QuestionAsked)
                session.Cancel();
        }

        Assert.That(events[^1].Kind, Is.EqualTo(IntelligenceAgentEventKind.TurnCancelled));
        Assert.That(events.Single(item => item.Kind == IntelligenceAgentEventKind.ToolCompleted).Result!.Code, Is.EqualTo(IntelligenceAgentToolCode.NOT_STARTED));
        Assert.That(IntelligenceConversationCheck.Problem(Next(session), 100), Is.Null, "the history stays sound");
    }

    [Test]
    public async Task AToolThatAsksThePersonItselfSpendsTheirTimeTest()
    {
        Registry.Register(new IntelligenceToolContribution(
            new IntelligenceToolDefinition { Owner = "test", Name = "open_dialog", Description = "Opens the application's dialog." },
            IntelligenceToolHandlerJson.OfCall(async (call, ct) =>
            {
                using (call.PersonIsAsked())
                    await Task.Delay(TimeSpan.FromMilliseconds(1200), ct);

                return JsonSerializer.SerializeToElement(new { file = "a.edf" });
            })));
        var model = new ScriptedProvider().ThenCall("open_dialog", "{}").ThenSay("Opened.");
        await using var session = Open(model, null, TimeSpan.FromMilliseconds(600));

        var events = await RunAsync(session, "Open a file");

        Assert.That(events[^1].Kind, Is.EqualTo(IntelligenceAgentEventKind.TurnCompleted), events[^1].Text);
    }

    #endregion

    #region Approval Tests

    [Test]
    public async Task AnAnswerApprovesNothingTest()
    {
        var model = new ScriptedProvider()
            .ThenCall("ask_person", """{"question":"May I ask for the weather?","kind":"one","options":[{"id":"yes","label":"Yes"},{"id":"no","label":"No"}]}""")
            .ThenCall("weather", """{"city":"Haifa"}""").ThenSay("I may not.");
        var broker = new ScriptedBroker(ScriptedBroker.Answer.Decline);
        await using var session = Runtime(new ApprovingPolicy()).OpenSession(new IntelligenceAgentSessionOptions
        {
            Provider = model, Approvals = broker, Questions = new ScriptedPerson(_ => new IntelligenceAnswer { OptionIds = ["yes"] })
        });

        await RunAsync(session, "Go on");

        Assert.That(broker.Asked.Single().ToolName, Is.EqualTo("weather"), "the approval is asked for all the same, and only for the application's tool");
        Assert.That(Ran, Is.Empty);
    }

    #endregion

    #region Tools

    private IIntelligenceAgentSession Open(ScriptedProvider model, IIntelligenceQuestionBroker? questions, TimeSpan? time = null)
    {
        return Runtime().OpenSession(new IntelligenceAgentSessionOptions
        {
            Provider = model, Questions = questions, Budget = new IntelligenceAgentBudget { TurnTimeout = time ?? TimeSpan.FromSeconds(30) }
        });
    }

    private static string Answered(ScriptedProvider model)
    {
        return string.Concat(model.Requests[^1].Messages[^1].Parts.OfType<IntelligenceToolResultPart>().SelectMany(part => part.Content).OfType<IntelligenceTextPart>().Select(part => part.Text));
    }

    #endregion
}
