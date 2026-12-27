using OutWit.Shared.Intelligence.Agent.Interfaces;
using OutWit.Shared.Intelligence.Agent.Model;
using OutWit.Shared.Intelligence.Agent.Tests.Fakes;
using OutWit.Shared.Intelligence.Providers.Model;
using OutWit.Shared.Intelligence.Providers.Utils;

namespace OutWit.Shared.Intelligence.Agent.Tests;

/// <summary>
/// Turns the application begins, told from a person's in the history and to the model; and words said while a turn runs,
/// which the model is told of with its next request, or which come back when it no longer is.
/// </summary>
[TestFixture]
public class IntelligenceAgentAddedWordsTests : IntelligenceAgentTestsBase
{
    #region Host Tests

    [Test]
    public async Task ATurnOfTheApplicationSaysWhoseItIsTest()
    {
        var model = new ScriptedProvider().ThenSay("I will wait.").ThenSay("Three events.");
        await using var session = Open(model);
        await RunAsync(session, "Analyse the record");

        var events = new List<IntelligenceAgentEvent>();
        await foreach (var item in session.RunTurnAsync(new IntelligenceHostTurn("The analysis is finished: 3 events. Go on.")))
            events.Add(item);

        var said = model.Requests[^1].Messages[^1];
        Assert.Multiple(() =>
        {
            Assert.That(events[^1].Text, Is.EqualTo("Three events."));
            Assert.That((said.Role, said.IsFromHost), Is.EqualTo((IntelligenceRole.User, true)));
            Assert.That(said.Text, Is.EqualTo("The application says this, not the person:\nThe analysis is finished: 3 events. Go on."), "any provider's model reads whose words they are");
            Assert.That(said.Words, Is.EqualTo("The analysis is finished: 3 events. Go on."), "a host that shows the conversation shows the words");
            Assert.That(model.Requests[^1].Messages[0].IsFromHost, Is.False);
            Assert.That(IntelligenceMessageJson.Read(IntelligenceMessageJson.Write(events[^1].Messages))[0].Is(said), Is.True, "it is kept so");
        });
    }

    [Test]
    public async Task ATurnOfTheApplicationThatSaysNothingIsRefusedTest()
    {
        await using var session = Open(new ScriptedProvider());

        Assert.That(async () => await session.RunTurnAsync(new IntelligenceHostTurn(" ")).GetAsyncEnumerator().MoveNextAsync(), Throws.ArgumentException);
        Assert.That(() => session.TryAdd(new IntelligenceUserTurn("")), Throws.ArgumentException);
    }

    #endregion

    #region Added Tests

    [Test]
    public async Task WordsAddedWhileAToolRunsGoWithItsAnswerTest()
    {
        IIntelligenceAgentSession? session = null;
        Register("analyse", _ =>
        {
            Assert.That(session!.TryAdd(new IntelligenceUserTurn("Only the night, please.")), Is.True);
            return "{}";
        });
        var model = new ScriptedProvider().ThenCall("analyse", "{}").ThenSay("The night has two.");
        await using (session = Open(model))
        {
            var events = await RunAsync(session, "Analyse the record");

            var told = model.Requests[^1].Messages;
            Assert.That(told.TakeLast(2).Select(message => message.Role), Is.EqualTo(new[] { IntelligenceRole.Tool, IntelligenceRole.User }));
            Assert.That(told[^1].Words, Is.EqualTo("Only the night, please."));
            Assert.That(events.Single(item => item.Kind == IntelligenceAgentEventKind.WordsAdded).Text, Is.EqualTo("Only the night, please."));
            Assert.That((events[^1].Text, events[^1].Untold.Count), Is.EqualTo(("The night has two.", 0)));
            Assert.That(events[^1].Messages.Select(message => message.Role),
                Is.EqualTo(new[] { IntelligenceRole.User, IntelligenceRole.Assistant, IntelligenceRole.Tool, IntelligenceRole.User, IntelligenceRole.Assistant }));
        }
    }

    [Test]
    public async Task WordsAddedWhileTheModelAnswersAreAnsweredInTheSameTurnTest()
    {
        IIntelligenceAgentSession? session = null;
        var model = new ScriptedProvider().Then(_ =>
        {
            session!.TryAdd(new IntelligenceUserTurn("And in Acre?"));
            session.TryAdd(new IntelligenceHostTurn("The network is back."));
            return Says("21 in Haifa.");
        }).ThenSay("20 in Acre.");
        await using (session = Open(model))
        {
            var events = await RunAsync(session, "The weather in Haifa?");

            Assert.That(Kinds(events).Count(kind => kind == IntelligenceAgentEventKind.TurnCompleted), Is.EqualTo(1));
            Assert.That(model.Requests[^1].Messages.Select(message => (message.Words, message.IsFromHost)),
                Is.EqualTo(new[] { ("The weather in Haifa?", false), ("21 in Haifa.", false), ("And in Acre?", false), ("The network is back.", true) }));
            Assert.That(events[^1].Text, Is.EqualTo("20 in Acre."));
        }
    }

    [Test]
    public async Task WordsLeftWithoutARequestComeBackTest()
    {
        IIntelligenceAgentSession? session = null;
        var model = new ScriptedProvider().Then(_ =>
        {
            session!.TryAdd(new IntelligenceUserTurn("And in Acre?"));
            return Says("21 in Haifa.");
        });
        await using (session = Open(model, budget: new IntelligenceAgentBudget { MaximumModelRounds = 1 }))
        {
            var events = await RunAsync(session, "The weather in Haifa?");

            Assert.That((events[^1].Kind, events[^1].Text), Is.EqualTo((IntelligenceAgentEventKind.TurnCompleted, "21 in Haifa.")), "the answer there is, is not lost to the budget");
            Assert.That(events[^1].Untold.Single().Words, Is.EqualTo("And in Acre?"));
            Assert.That(session.Transcript, Has.Count.EqualTo(2));
        }
    }

    [Test]
    public async Task WordsOfATurnTheModelNeverAnsweredComeBackTest()
    {
        IIntelligenceAgentSession? session = null;
        var model = new ScriptedProvider().Then(_ =>
        {
            session!.TryAdd(new IntelligenceUserTurn("And in Acre?"));
            throw new InvalidOperationException("broken");
        });
        await using (session = Open(model))
        {
            var events = await RunAsync(session, "The weather in Haifa?");

            Assert.That(events[^1].Kind, Is.EqualTo(IntelligenceAgentEventKind.TurnFailed));
            Assert.That(events[^1].Untold.Single().Words, Is.EqualTo("And in Acre?"));
            Assert.That(session.Transcript, Is.Empty);
        }
    }

    [Test]
    public async Task WordsTakenForARequestThatFailedComeBackTooTest()
    {
        IIntelligenceAgentSession? session = null;
        var state = new SpeakingState(() => session!.TryAdd(new IntelligenceUserTurn("And in Acre?")));
        var model = new ScriptedProvider { Failure = new InvalidOperationException("broken") };
        await using (session = Open(model, context: [state]))
        {
            var events = await RunAsync(session, "The weather in Haifa?");

            Assert.That(model.Requests.Single().Messages, Has.Count.EqualTo(2), "said before the first request, they are in it");
            Assert.That(events[^1].Untold.Single().Words, Is.EqualTo("And in Acre?"), "the history does not hold them");
            Assert.That(session.Transcript, Is.Empty);
        }
    }

    [Test]
    public async Task WithoutATurnNothingIsAddedTest()
    {
        await using var session = Open(new ScriptedProvider().ThenSay("Fine."));

        Assert.That(session.TryAdd(new IntelligenceUserTurn("Hello")), Is.False);
        await foreach (var item in session.RunTurnAsync(new IntelligenceUserTurn("How are you?")))
            if (item.Kind == IntelligenceAgentEventKind.TurnCompleted)
                Assert.That(session.TryAdd(new IntelligenceUserTurn("Hello")), Is.False, "a turn that ended takes no more");

        Assert.That(session.TryAdd(new IntelligenceUserTurn("Hello")), Is.False);
    }

    [Test]
    public async Task TheReviewIsGivenTheWordsAnsweredTest()
    {
        IIntelligenceAgentSession? session = null;
        var asked = new List<(string Question, bool IsAskedAgain)>();
        var review = new ScriptedReview(turn =>
        {
            asked.Add((turn.Question, turn.IsAskedAgain));
            return asked.Count is 1 or 3 ? IntelligenceAnswerVerdict.AskAgain("Say it better.") : IntelligenceAnswerVerdict.ACCEPT;
        });
        var model = new ScriptedProvider().ThenSay("Warm.").Then(_ =>
        {
            session!.TryAdd(new IntelligenceUserTurn("And in Acre?"));
            return Says("21 in Haifa.");
        }).ThenSay("Cool.").ThenSay("20 in Acre.");
        await using (session = Runtime().OpenSession(new IntelligenceAgentSessionOptions { Provider = model, Review = review }))
        {
            var events = await RunAsync(session, "The weather in Haifa?");

            Assert.That(events[^1].Text, Is.EqualTo("20 in Acre."));
            Assert.That(asked, Is.EqualTo(new[]
            {
                ("The weather in Haifa?", false), ("The weather in Haifa?", true), ("The weather in Haifa?\n\nAnd in Acre?", false), ("The weather in Haifa?\n\nAnd in Acre?", true)
            }), "each answer may be sent back once");
        }
    }

    #endregion

    #region Nested

    // Something is said the first time the application's state is read.
    private sealed class SpeakingState(Action speak) : IIntelligenceContextProvider
    {
        private Action? m_speak = speak;

        public string Id => "speaking";

        public ValueTask<IntelligenceContextSnapshot?> GetContextAsync(string sessionId, CancellationToken cancellationToken)
        {
            m_speak?.Invoke();
            m_speak = null;
            return default;
        }
    }

    #endregion

    #region Tools

    private static IntelligenceConversationResponse Says(string text)
    {
        return new IntelligenceConversationResponse
        {
            Message = new IntelligenceMessage { Role = IntelligenceRole.Assistant, Parts = [new IntelligenceTextPart(text)] }, Stop = IntelligenceConversationStopKind.Complete, ModelId = "scripted"
        };
    }

    #endregion
}
