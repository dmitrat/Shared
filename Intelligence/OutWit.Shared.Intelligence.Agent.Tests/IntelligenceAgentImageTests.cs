using System.Text.Json;
using OutWit.Shared.Intelligence.Agent.Interfaces;
using OutWit.Shared.Intelligence.Agent.Model;
using OutWit.Shared.Intelligence.Agent.Tests.Fakes;
using OutWit.Shared.Intelligence.Providers.Exceptions;
using OutWit.Shared.Intelligence.Providers.Model;
using OutWit.Shared.Intelligence.Providers.Utils;
using OutWit.Shared.Intelligence.Tools;
using OutWit.Shared.Intelligence.Tools.Model;

namespace OutWit.Shared.Intelligence.Agent.Tests;

/// <summary>
/// Images in tools' answers: in their place for a model that takes them there, right after the round's answers for a
/// service that does not, as their descriptions for a model that does not see; within the budget; and always whole in the
/// history.
/// </summary>
[TestFixture]
public class IntelligenceAgentImageTests : IntelligenceAgentTestsBase
{
    #region Constants

    private const IntelligenceCapabilityState YES = IntelligenceCapabilityState.Supported;

    private const IntelligenceCapabilityState NO = IntelligenceCapabilityState.Unsupported;

    #endregion

    #region Place Tests

    [TestCase(YES)]
    [TestCase(IntelligenceCapabilityState.Unknown)]
    public async Task AnAnswerGoesInTheOrderOfItsPartsTest(IntelligenceCapabilityState state)
    {
        Chart();
        var model = Model(state, state).ThenCall("chart", "{}").ThenSay("It grows.");
        await using var session = Open(model);

        await RunAsync(session, "What is it?");

        var content = Answer(model.Requests[^1]).Content;
        Assert.Multiple(() =>
        {
            Assert.That(Told(content), Is.EqualTo(new[] { """{"total":120}""", "image/png 9", "By month." }));
            Assert.That(((IntelligenceImagePart)content[1]).Description, Is.EqualTo("Sales by month"));
            Assert.That(model.Requests[^1].Messages[^1].Role, Is.EqualTo(IntelligenceRole.Tool), "nothing goes beside it");
        });
    }

    [Test]
    public async Task ForAServiceThatTakesNoneThereTheyFollowTheRoundsAnswersTest()
    {
        Chart();
        var model = Model(YES, NO).Then(_ => ScriptedProvider.Calls(("a", "chart", "{}"), ("b", "weather", """{"city":"Haifa"}"""), ("c", "chart", """{"year":2}"""))).ThenSay("It grows.").ThenSay("Yes.");
        await using var session = Open(model);

        await RunAsync(session, "What is it?");
        await RunAsync(session, "Sure?");

        var told = model.Requests[1].Messages;
        Assert.Multiple(() =>
        {
            Assert.That(told.Select(message => message.Role), Is.EqualTo(new[] { IntelligenceRole.User, IntelligenceRole.Assistant, IntelligenceRole.Tool, IntelligenceRole.User }));
            Assert.That(told[2].Parts.Cast<IntelligenceToolResultPart>().Select(part => string.Concat(Told(part.Content))), Is.EqualTo(new[]
            {
                """{"total":120}[image 1, in the next message]By month.""", """{ "city": "Haifa", "celsius": 21 }""", """{"total":120}[image 2, in the next message]By month."""
            }));
            Assert.That(Told(told[3].Parts), Is.EqualTo(new[]
            {
                "image/png 9", "[image 1, from the answer of the tool 'chart': Sales by month]\n", "image/png 9", "[image 2, from the answer of the tool 'chart': Sales by month]\n"
            }), "an image stands before its words");
            Assert.That(told[3].Words, Is.Empty, "no person said it");
            Assert.That(IntelligenceMessageJson.Write(model.Requests[2].Messages.Take(4).ToList()), Is.EqualTo(IntelligenceMessageJson.Write(told)), "every later request begins with the same");
            Assert.That(session.Transcript.Select(message => message.Role),
                Is.EqualTo(new[] { IntelligenceRole.User, IntelligenceRole.Assistant, IntelligenceRole.Tool, IntelligenceRole.Assistant, IntelligenceRole.User, IntelligenceRole.Assistant }));
            Assert.That(Told(((IntelligenceToolResultPart)session.Transcript[2].Parts[0]).Content), Does.Contain("image/png 9"), "the history keeps it where it was");
        });
    }

    [Test]
    public async Task AModelThatDoesNotSeeReadsTheDescriptionTest()
    {
        Chart();
        var model = Model(NO, NO).ThenCall("chart", "{}").ThenSay("I cannot see it; the total is 120.");
        await using var session = Open(model);

        var events = await RunAsync(session, "What is it?");

        Assert.That(string.Concat(Told(Answer(model.Requests[^1]).Content)), Is.EqualTo("""{"total":120}[image not shown to this model: Sales by month]By month."""));
        Assert.That(events[^1].Kind, Is.EqualTo(IntelligenceAgentEventKind.TurnCompleted));
    }

    [Test]
    public async Task AModelFoundNotToSeeIsAskedOnceMoreWithTheDescriptionTest()
    {
        Chart();
        var model = Model(IntelligenceCapabilityState.Unknown, IntelligenceCapabilityState.Unknown);
        model.ThenCall("chart", "{}").Then(_ => throw Found(model)).ThenSay("The total is 120.");
        await using var session = Open(model);

        var events = await RunAsync(session, "What is it?");

        Assert.That(events[^1].Text, Is.EqualTo("The total is 120."));
        Assert.That(string.Concat(Told(Answer(model.Requests[^1]).Content)), Does.Contain("[image not shown to this model: Sales by month]"));
        Assert.That(Kinds(events).Count(kind => kind == IntelligenceAgentEventKind.ModelRequestStarted), Is.EqualTo(2));
    }

    [Test]
    public async Task ThePersonsOwnImageIsRefusedByAModelThatDoesNotSeeTest()
    {
        var model = Model(IntelligenceCapabilityState.Unknown, IntelligenceCapabilityState.Unknown);
        model.Then(_ => throw Found(model)).Then(_ => throw Found(model));
        await using var session = Open(model);

        var events = new List<IntelligenceAgentEvent>();
        await foreach (var item in session.RunTurnAsync(new IntelligenceUserTurn("What is it?") { Images = [new IntelligenceImagePart("image/png", [1])] }))
            events.Add(item);

        Assert.That((events[^1].Ending, events[^1].Capability), Is.EqualTo((IntelligenceTurnEnding.CapabilityMissing, IntelligenceCapability.VisionInput)), "the person is told, not answered blindly");
        Assert.That(model.Requests.Select(request => request.Messages[0].Parts.OfType<IntelligenceImagePart>().Count()), Is.EqualTo(new[] { 1, 1 }), "it was not taken out behind their back");
    }

    [Test]
    public async Task AServerThatRefusesAnImageUnexplainedIsAskedWithTheDescriptionAndRememberedTest()
    {
        Chart();
        var model = Model(IntelligenceCapabilityState.Unknown, NO).ThenCall("chart", "{}").Then(_ => throw Refused()).ThenSay("The total is 120.").ThenSay("Yes.");
        await using var session = Open(model);

        var events = await RunAsync(session, "What is it?");
        await RunAsync(session, "Sure?");

        Assert.Multiple(() =>
        {
            Assert.That(events[^1].Text, Is.EqualTo("The total is 120."));
            Assert.That(model.Requests.Select(request => request.Messages.Count(message => message.Parts.Any(part => part is IntelligenceImagePart))), Is.EqualTo(new[] { 0, 1, 0, 0 }),
                "the second turn does not try the image again");
            Assert.That(string.Concat(Told(Answer(model.Requests[^1]).Content)), Does.Contain("[image not shown to this model: Sales by month]"));
            Assert.That(Told(((IntelligenceToolResultPart)session.Transcript[2].Parts[0]).Content), Does.Contain("image/png 9"), "the history keeps it");
        });
    }

    [Test]
    public async Task ARefusalThatIsNotAboutTheImageIsToldAsItWasTest()
    {
        Chart();
        var model = Model(IntelligenceCapabilityState.Unknown, NO).ThenCall("chart", "{}").Then(_ => throw Refused())
            .Then(_ => throw new IntelligenceTransportException(null, IntelligenceTransportErrorCode.Network)).Then(_ => throw Refused()).ThenSay("It grows.");
        await using var session = Open(model);

        var events = await RunAsync(session, "What is it?");
        await RunAsync(session, "Again?");

        Assert.That(events[^1].TransportError, Is.EqualTo(IntelligenceTransportErrorCode.Rejected), "the first refusal, not what came after");
        Assert.That(model.Requests, Has.Count.EqualTo(5), "nothing was learned: the image is tried again");
    }

    [TestCase(YES, true)]
    [TestCase(IntelligenceCapabilityState.Unknown, false)]
    public async Task ARefusalIsNotAskedAgainWhereNothingWouldChangeTest(IntelligenceCapabilityState sees, bool hasImage)
    {
        Chart();
        var model = Model(sees, NO);
        if (hasImage)
            model.ThenCall("chart", "{}");
        model.Then(_ => throw Refused());
        await using var session = Open(model);

        var events = await RunAsync(session, "What is it?");

        Assert.That(events[^1].TransportError, Is.EqualTo(IntelligenceTransportErrorCode.Rejected));
        Assert.That(model.Requests, Has.Count.EqualTo(hasImage ? 2 : 1));
    }

    [Test]
    public async Task AFullContextIsNotTakenForAModelThatDoesNotSeeTest()
    {
        Chart();
        var model = Model(IntelligenceCapabilityState.Unknown, NO).ThenCall("chart", "{}")
            .Then(_ => throw new IntelligenceTransportException(null, IntelligenceTransportErrorCode.Rejected, 400, null, isContextFull: true));
        await using var session = Open(model);

        var events = await RunAsync(session, "What is it?");

        Assert.That(events[^1].Ending, Is.EqualTo(IntelligenceTurnEnding.ContextFull));
        Assert.That(model.Requests, Has.Count.EqualTo(2));
    }

    [Test]
    public async Task AnAnswerThatBrokeOffIsNotSaidTwiceTest()
    {
        Chart();
        var model = Model(IntelligenceCapabilityState.Unknown, NO).ThenCall("chart", "{}").ThenSay("It grows.");
        model.BreaksAfterText = Refused();
        await using var session = Open(model);

        var events = await RunAsync(session, "What is it?");

        Assert.That(events[^1].TransportError, Is.EqualTo(IntelligenceTransportErrorCode.Rejected));
        Assert.That(model.Requests, Has.Count.EqualTo(2));
    }

    #endregion

    #region Budget Tests

    [TestCase(1, 1000L, 12, 1000L, "1 1", "the answer's limit")]
    [TestCase(4, 10L, 12, 1000L, "1 1", "the answer's limit")]
    [TestCase(4, 1000L, 3, 1000L, "2 1", "the turn's limit")]
    [TestCase(4, 1000L, 12, 20L, "2 0", "the turn's limit")]
    public async Task AnImagePastTheBudgetIsDescribedTest(int images, long bytes, int turnImages, long turnBytes, string sent, string why)
    {
        Register(2);
        var model = Model(YES, YES).ThenCall("chart", "{}").ThenCall("chart", """{"year":2}""").ThenSay("It grows.");
        await using var session = Open(model, budget: new IntelligenceAgentBudget
        {
            MaximumToolResultImages = images, MaximumToolResultImageBytes = bytes, MaximumTurnImages = turnImages, MaximumTurnImageBytes = turnBytes
        });

        await RunAsync(session, "What is it?");

        var answers = model.Requests[^1].Messages.SelectMany(message => message.Parts).OfType<IntelligenceToolResultPart>().Select(part => Told(part.Content)).ToList();
        Assert.That(string.Join(' ', answers.Select(answer => answer.Count(item => item == "image/png 9"))), Is.EqualTo(sent));
        Assert.That(string.Concat(answers.SelectMany(answer => answer)), Does.Contain($"[image not sent, {why} is reached: Sales by month]"));
    }

    [Test]
    public async Task TextIsCutAndTheImageStaysWholeTest()
    {
        Chart();
        var model = Model(YES, YES).ThenCall("chart", "{}").ThenSay("It grows.");
        await using var session = Open(model, budget: new IntelligenceAgentBudget { MaximumToolResultCharacters = 15 });

        await RunAsync(session, "What is it?");

        Assert.That(Told(Answer(model.Requests[^1]).Content), Is.EqualTo(new[] { """{"total":120}""", "image/png 9", "By … (cut: 7 more characters)" }));
    }

    [Test]
    public void ALimitBelowNoneIsRefusedTest()
    {
        Assert.That(() => Open(new ScriptedProvider(), budget: new IntelligenceAgentBudget { MaximumTurnImages = -1 }), Throws.InstanceOf<ArgumentOutOfRangeException>());
    }

    #endregion

    #region Tools

    private void Chart()
    {
        Register(1);
    }

    private void Register(int images)
    {
        var picture = new IntelligenceToolImagePart(new byte[9], "image/png", "Sales by month");
        Registry.Register(new IntelligenceToolContribution(
            new IntelligenceToolDefinition { Owner = "test", Name = "chart", Description = "A chart of the sales.", InputSchema = """{ "type": "object", "additionalProperties": true }""" },
            new IntelligenceToolHandlerResult((_, _) => Task.FromResult(IntelligenceToolResult.Succeeded(
            [
                new IntelligenceToolJsonPart(JsonSerializer.SerializeToElement(new { total = 120 })), .. Enumerable.Repeat(picture, images), new IntelligenceToolTextPart("By month.")
            ])))));
    }

    private static ScriptedProvider Model(IntelligenceCapabilityState sees, IntelligenceCapabilityState seesInAnswers)
    {
        return new ScriptedProvider
        {
            Capabilities = IntelligenceCapabilities.Known((IntelligenceCapability.ToolCalling, YES), (IntelligenceCapability.VisionInput, sees), (IntelligenceCapability.ImageToolResults, seesInAnswers))
        };
    }

    // As a local service does: only a request shows what the model takes.
    private static IntelligenceCapabilityException Found(ScriptedProvider model)
    {
        model.Capabilities = Model(NO, NO).Capabilities;
        return new IntelligenceCapabilityException(null, IntelligenceCapability.VisionInput);
    }

    private static IntelligenceTransportException Refused()
    {
        return new IntelligenceTransportException(null, IntelligenceTransportErrorCode.Rejected);
    }

    private static IntelligenceToolResultPart Answer(IntelligenceConversationRequest request)
    {
        return request.Messages.SelectMany(message => message.Parts).OfType<IntelligenceToolResultPart>().Last();
    }

    private static string[] Told(IEnumerable<IntelligencePart> parts)
    {
        return parts.Select(part => part switch
        {
            IntelligenceTextPart text => text.Text,
            IntelligenceImagePart image => $"{image.MediaType} {image.Data.Length}",
            _ => part.GetType().Name
        }).ToArray();
    }

    #endregion
}
