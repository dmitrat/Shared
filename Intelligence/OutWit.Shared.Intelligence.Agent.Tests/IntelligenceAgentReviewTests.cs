using OutWit.Shared.Intelligence.Agent.Interfaces;
using OutWit.Shared.Intelligence.Agent.Model;
using OutWit.Shared.Intelligence.Agent.Tests.Fakes;
using OutWit.Shared.Intelligence.Providers.Model;
using OutWit.Shared.Intelligence.Providers.Utils;

namespace OutWit.Shared.Intelligence.Agent.Tests;

/// <summary>
/// The host's look at an answer before the turn ends with it: it sees what the model read, sends the answer back once,
/// or puts its own words in its place, and what the person was not given is not shown to them later either.
/// </summary>
[TestFixture]
public sealed class IntelligenceAgentReviewTests : IntelligenceAgentTestsBase
{
    #region Constants

    private const string CITY = """{"city":"Haifa"}""";

    private const string SORRY = "Sorry, I cannot help with that.";

    #endregion

    #region Accept Tests

    [Test]
    public async Task TheReviewSeesWhatTheAnswerRestsOnTest()
    {
        var review = new ScriptedReview(_ => IntelligenceAnswerVerdict.ACCEPT);
        await using var session = Open(new ScriptedProvider().ThenCall("weather", CITY).ThenCall("nothing", "{}").ThenSay("21 °C."), review);

        var events = await RunAsync(session, "Weather?");

        var record = review.Records.Single();
        Assert.Multiple(() =>
        {
            Assert.That((record.Question, record.Answer, record.Ending, record.IsAskedAgain), Is.EqualTo(("Weather?", "21 °C.", IntelligenceTurnEnding.Completed, false)));
            Assert.That((record.SessionId, record.TurnId), Is.EqualTo((session.Id, events[0].TurnId)));
            Assert.That(record.Calls.Select(call => (call.Name, call.Arguments, call.Result.IsSucceeded)), Is.EqualTo(new[] { ("weather", CITY, true), ("nothing", "{}", false) }));
            Assert.That(record.Calls[0].Result.Json!.Value.GetProperty("celsius").GetInt32(), Is.EqualTo(21));
            Assert.That(record.Clone().Is(record), Is.True);
            Assert.That((events[^1].Kind, events[^1].Text), Is.EqualTo((IntelligenceAgentEventKind.TurnCompleted, "21 °C.")));
            Assert.That(Kinds(events), Has.None.EqualTo(IntelligenceAgentEventKind.AnswerReplaced));
        });
    }

    #endregion

    #region Ask Again Tests

    [Test]
    public async Task AnAnswerSentBackIsGivenOnceMoreTest()
    {
        var review = new ScriptedReview(record => record.Question == "Weather?" && record.Calls.Count == 0 ? IntelligenceAnswerVerdict.AskAgain("you read nothing of the weather") : IntelligenceAnswerVerdict.ACCEPT);
        var model = new ScriptedProvider().Then(_ => Thinking("one", "Rain, I think.")).ThenCall("weather", CITY).ThenSay("21 °C.").ThenSay("Welcome.");
        await using var session = Open(model, review);

        var events = await RunAsync(session, "Weather?");
        await RunAsync(session, "Thanks");

        Assert.Multiple(() =>
        {
            Assert.That(events.Count(item => item.Kind == IntelligenceAgentEventKind.AnswerReplaced), Is.EqualTo(1));
            Assert.That(events.Single(item => item.Kind == IntelligenceAgentEventKind.AnswerReplaced).Text, Is.Null, "another answer comes");
            Assert.That((events[^1].Kind, events[^1].Text), Is.EqualTo((IntelligenceAgentEventKind.TurnCompleted, "21 °C.")));
            Assert.That(model.Requests[1].Messages[^1].Text, Does.EndWith("you read nothing of the weather"));
            Assert.That(model.Requests[1].Messages[1].Continuation, Is.EqualTo("one"), "the model goes on from its own answer");
            Assert.That(session.Transcript.Select(message => message.Words).Where(words => words.Length > 0), Is.EqualTo(new[] { "Weather?", "21 °C.", "Thanks", "Welcome." }),
                "the person is not shown it later either");
            Assert.That(IntelligenceMessageJson.Read(IntelligenceMessageJson.Write(events[^1].Messages))[1].IsWithdrawn, Is.True);
        });
        for (var index = 1; index < model.Requests.Count; index++)
            Assert.That(Told(model.Requests[index]).Take(model.Requests[index - 1].Messages.Count), Is.EqualTo(Told(model.Requests[index - 1])), "the history is only added to");
    }

    [Test]
    public async Task AnAnswerIsSentBackOnlyOnceTest()
    {
        var review = new ScriptedReview(_ => IntelligenceAnswerVerdict.AskAgain("no"));
        await using var session = Open(new ScriptedProvider().ThenSay("Rain.").ThenSay("Snow."), review);

        var events = await RunAsync(session, "Weather?");

        Assert.That(review.Records.Select(record => record.IsAskedAgain), Is.EqualTo(new[] { false, true }));
        Assert.That((events[^1].Kind, events[^1].Ending), Is.EqualTo((IntelligenceAgentEventKind.TurnFailed, IntelligenceTurnEnding.Failed)));
        Assert.That(events[^1].Messages.Select(message => message.Words), Has.None.EqualTo("Rain.").And.None.EqualTo("Snow."), "neither is shown later");
    }

    [Test]
    public async Task CallsOfAnAnswerCutShortAreAnsweredBeforeTheModelIsAskedAgainTest()
    {
        var review = new ScriptedReview(record => record.IsAskedAgain ? IntelligenceAnswerVerdict.ACCEPT : IntelligenceAnswerVerdict.AskAgain("it was cut"));
        var model = new ScriptedProvider().Then(_ =>
        {
            var response = ScriptedProvider.Calls(("a", "weather", CITY));
            response.Stop = IntelligenceConversationStopKind.OutputLimit;
            return response;
        }).ThenSay("21 °C.");
        await using var session = Open(model, review);

        var events = await RunAsync(session, "Weather?");

        Assert.That(IntelligenceConversationCheck.Problem(model.Requests[1], 100000), Is.Null);
        Assert.That(events[^1].Text, Is.EqualTo("21 °C."));
        Assert.That(Ran, Is.Empty);
    }

    #endregion

    #region Replace Tests

    [Test]
    public async Task TheHostsWordsTakeTheAnswersPlaceTest()
    {
        var review = new ScriptedReview(record => record.Answer.StartsWith("Rain") ? IntelligenceAnswerVerdict.Replace(SORRY) : IntelligenceAnswerVerdict.ACCEPT);
        var model = new ScriptedProvider().Then(_ => Thinking("one", "Rain, I think.")).ThenSay("Because I read nothing.");
        await using var session = Open(model, review);

        var events = await RunAsync(session, "Weather?");
        await RunAsync(session, "Why not?");

        Assert.Multiple(() =>
        {
            Assert.That(events.Single(item => item.Kind == IntelligenceAgentEventKind.AnswerReplaced).Text, Is.EqualTo(SORRY));
            Assert.That((events[^1].Kind, events[^1].Text, events[^1].Ending), Is.EqualTo((IntelligenceAgentEventKind.TurnCompleted, SORRY, IntelligenceTurnEnding.Completed)));
            Assert.That(model.Requests[1].Messages.Select(message => message.Text), Is.EqualTo(new[] { "Weather?", SORRY, "Why not?" }), "the model goes on from what the person was told");
            Assert.That(model.Requests[1].Messages[1].Continuation, Is.Null, "its thinking was for the other answer");
        });
    }

    [TestCase(IntelligenceConversationStopKind.Refused, "", IntelligenceTurnEnding.Declined)]
    [TestCase(IntelligenceConversationStopKind.Complete, "", IntelligenceTurnEnding.EmptyAnswer)]
    [TestCase(IntelligenceConversationStopKind.Incomplete, "It is", IntelligenceTurnEnding.CutOff)]
    [TestCase(IntelligenceConversationStopKind.OutputLimit, "It is", IntelligenceTurnEnding.OutputLimit)]
    public async Task AModelThatGaveNoAnswerIsSpokenForTest(IntelligenceConversationStopKind stop, string text, IntelligenceTurnEnding ending)
    {
        var review = new ScriptedReview(record => record.Ending == IntelligenceTurnEnding.Completed ? IntelligenceAnswerVerdict.ACCEPT : IntelligenceAnswerVerdict.Replace(SORRY));
        var model = new ScriptedProvider().Then(_ => new IntelligenceConversationResponse
        {
            Message = new IntelligenceMessage { Role = IntelligenceRole.Assistant, Parts = text.Length == 0 ? [] : [new IntelligenceTextPart(text)] }, Stop = stop
        });
        await using var session = Open(model, review);

        var last = (await RunAsync(session, "Weather?"))[^1];

        Assert.That((last.Kind, last.Text, last.Ending), Is.EqualTo((IntelligenceAgentEventKind.TurnCompleted, SORRY, ending)), "the person has an answer, the log knows why");
        Assert.That(session.Transcript.Select(message => message.Words), Is.EqualTo(new[] { "Weather?", SORRY }));
    }

    #endregion

    #region Failure Tests

    [Test]
    public async Task AReviewThatFailsFailsTheTurnTest()
    {
        await using var broken = Open(new ScriptedProvider().ThenSay("Rain."), new ScriptedReview(_ => throw new InvalidOperationException("no")));
        await using var silent = Open(new ScriptedProvider().ThenSay("Rain."), new ScriptedReview(_ => null!));

        foreach (var session in new[] { broken, silent })
        {
            var last = (await RunAsync(session, "Weather?"))[^1];
            Assert.That((last.Kind, last.Ending, last.Text), Is.EqualTo((IntelligenceAgentEventKind.TurnFailed, IntelligenceTurnEnding.Failed, "the answer could not be reviewed")));
            Assert.That(last.Messages.Select(message => (message.IsWithdrawn, message.Text)), Is.EqualTo(new[] { (false, "Weather?"), (true, "Rain.") }), "an answer no one looked at is not shown later");
        }
    }

    [Test]
    public void AnAnswerIsReplacedWithWordsTest()
    {
        Assert.That(() => IntelligenceAnswerVerdict.Replace(" "), Throws.ArgumentException);
        Assert.That(IntelligenceAnswerVerdict.Replace(SORRY).Clone().Is(IntelligenceAnswerVerdict.Replace(SORRY)), Is.True);
        Assert.That(IntelligenceAnswerVerdict.Replace(SORRY).Is(IntelligenceAnswerVerdict.AskAgain(SORRY)), Is.False);
    }

    #endregion

    #region Tools

    private IIntelligenceAgentSession Open(ScriptedProvider model, IIntelligenceAnswerReview review)
    {
        return Runtime().OpenSession(new IntelligenceAgentSessionOptions { Provider = model, Instructions = "You operate a weather application.", Review = review });
    }

    private static IntelligenceConversationResponse Thinking(string continuation, string text)
    {
        return new IntelligenceConversationResponse
        {
            Message = new IntelligenceMessage { Role = IntelligenceRole.Assistant, Parts = [new IntelligenceTextPart(text)], Continuation = continuation, ContinuationProvider = "scripted" },
            Stop = IntelligenceConversationStopKind.Complete
        };
    }

    // What the model is sent of each message: whether a person is shown it is not.
    private static string[] Told(IntelligenceConversationRequest request)
    {
        return request.Messages.Select(message =>
        {
            var said = message.Clone();
            said.IsWithdrawn = false;
            return IntelligenceMessageJson.Write([said]);
        }).ToArray();
    }

    #endregion
}
