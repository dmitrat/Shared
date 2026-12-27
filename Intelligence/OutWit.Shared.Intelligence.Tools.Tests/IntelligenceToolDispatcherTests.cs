using System.Text.Json;
using Microsoft.Extensions.Logging;
using OutWit.Shared.Intelligence.Tools.Exceptions;
using OutWit.Shared.Intelligence.Tools.Interfaces;
using OutWit.Shared.Intelligence.Tools.Model;
using OutWit.Shared.Intelligence.Tools.Schema;

namespace OutWit.Shared.Intelligence.Tools.Tests;

/// <summary>
/// The one way a call reaches a tool: an unknown name, arguments the tool does not take, a call the host's policy
/// denies or wants approved never run the handler; a refusal, a fault and an answer otherwise than declared each end
/// as their own status; a fault says nothing of its exception unless the host chooses; a cancelled call is cancelled.
/// </summary>
[TestFixture]
public class IntelligenceToolDispatcherTests
{
    #region Constants

    private const string RUN_SCHEMA = """
        { "type": "object", "properties": { "spec": { "type": "string" }, "waitSeconds": { "type": "integer", "minimum": 0, "maximum": 600 } }, "required": ["spec"] }
        """;

    #endregion

    #region Fields

    private IntelligenceToolRegistry m_registry = null!;

    private List<JsonElement> m_ran = null!;

    #endregion

    #region Setup

    [SetUp]
    public void Setup()
    {
        m_registry = new IntelligenceToolRegistry();
        m_ran = [];
    }

    #endregion

    #region Gate Tests

    [Test]
    public async Task ACallThatSucceedsCarriesTheAnswerAndItsIdsTest()
    {
        Register("run", RUN_SCHEMA, arguments => JsonSerializer.SerializeToElement(new { job = "j1", spec = arguments.GetProperty("spec").GetString() }));
        var invocation = Call("run", """{ "spec": "a.json" }""");

        var result = await Dispatcher().InvokeAsync(invocation, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(IntelligenceToolStatus.Succeeded));
            Assert.That(result.Json!.Value.GetProperty("spec").GetString(), Is.EqualTo("a.json"));
            Assert.That((result.Tool, result.InvocationId), Is.EqualTo(("run", invocation.InvocationId)));
            Assert.That(result.Message, Is.Empty);
        });
    }

    [Test]
    public async Task AToolNotThereIsNotAvailableTest()
    {
        var result = await Dispatcher().InvokeAsync(Call("guess_me", "{ }"), CancellationToken.None);

        Assert.That((result.Status, result.Code, result.Message),
            Is.EqualTo((IntelligenceToolStatus.NotAvailable, IntelligenceToolDispatcher.UNKNOWN_TOOL, "there is no tool 'guess_me' here")));
    }

    [TestCase("""{ }""", "the argument 'spec' is required")]
    [TestCase("""{ "spec": "a.json", "waitSeconds": 900 }""", "the argument 'waitSeconds' is 900; the most it takes is 600")]
    [TestCase("""{ "spec": "a.json", "as": "admin" }""", "the tool takes no argument 'as'; it takes: spec, waitSeconds")]
    public async Task ArgumentsTheToolDoesNotTakeNeverReachItTest(string arguments, string why)
    {
        Register("run", RUN_SCHEMA, _ => Ok());

        var result = await Dispatcher().InvokeAsync(Call("run", arguments), CancellationToken.None);

        Assert.That((result.Status, result.Code, result.Message), Is.EqualTo((IntelligenceToolStatus.InvalidArguments, IntelligenceToolDispatcher.INVALID_ARGUMENTS, why)));
        Assert.That(m_ran, Is.Empty, "the handler never ran");
    }

    #endregion

    #region Policy Tests

    [Test]
    public async Task ACallThePolicyDeniesNeverRunsTest()
    {
        Register("run", RUN_SCHEMA, _ => Ok());
        var policy = new Deciding(IntelligenceToolDecision.Deny("runs are not for agents here"));

        var result = await Dispatcher(policy).InvokeAsync(Call("run", """{ "spec": "a.json" }"""), CancellationToken.None);

        Assert.That((result.Status, result.Code, result.Message), Is.EqualTo((IntelligenceToolStatus.Refused, IntelligenceToolDispatcher.DENIED, "runs are not for agents here")));
        Assert.That(m_ran, Is.Empty);
        Assert.That(policy.Asked.Single().Definition.Name, Is.EqualTo("run"), "the policy is asked with the catalog's tool");
    }

    [Test]
    public async Task ACallThatNeedsApprovalWaitsForItTest()
    {
        Register("run", RUN_SCHEMA, _ => Ok());

        var result = await Dispatcher(new Deciding(IntelligenceToolDecision.RequireApproval("a run spends the lab's budget"))).InvokeAsync(Call("run", """{ "spec": "a.json" }"""), CancellationToken.None);

        Assert.That((result.Status, result.Code), Is.EqualTo((IntelligenceToolStatus.ApprovalRequired, IntelligenceToolDispatcher.APPROVAL_REQUIRED)));
        Assert.That(m_ran, Is.Empty);
    }

    [Test]
    public async Task ThePolicyIsAskedOnlyOfArgumentsTheToolTakesTest()
    {
        Register("run", RUN_SCHEMA, _ => Ok());
        var policy = new Deciding(IntelligenceToolDecision.ALLOW);

        await Dispatcher(policy).InvokeAsync(Call("run", """{ "waitSeconds": "x" }"""), CancellationToken.None);

        Assert.That(policy.Asked, Is.Empty);
    }

    #endregion

    #region Ending Tests

    [Test]
    public async Task AToolsRefusalIsARefusalWithItsWordsAndCodeTest()
    {
        Register("run", RUN_SCHEMA, _ => throw new IntelligenceToolRefusedException("no such spec: a.json", "spec-missing"));

        var result = await Dispatcher().InvokeAsync(Call("run", """{ "spec": "a.json" }"""), CancellationToken.None);

        Assert.That((result.Status, result.Code, result.Message), Is.EqualTo((IntelligenceToolStatus.Refused, "spec-missing", "no such spec: a.json")));
    }

    [Test]
    public async Task AFaultSaysNothingOfItsExceptionUnlessTheHostChoosesTest()
    {
        Register("run", RUN_SCHEMA, _ => throw new InvalidOperationException("password=hunter2 in C:\\secret"));
        var logger = new Recording();

        var silent = await Dispatcher(logger: logger).InvokeAsync(Call("run", """{ "spec": "a.json" }"""), CancellationToken.None);
        var said = await new IntelligenceToolDispatcher(m_registry, describeFault: (tool, exception) => $"{tool} failed: {exception.Message}")
            .InvokeAsync(Call("run", """{ "spec": "a.json" }"""), CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That((silent.Status, silent.Code, silent.Message), Is.EqualTo((IntelligenceToolStatus.Failed, IntelligenceToolDispatcher.FAULT, "the tool 'run' failed")));
            Assert.That(said.Message, Is.EqualTo("run failed: password=hunter2 in C:\\secret"));
            Assert.That(logger.Exceptions.Single(), Is.TypeOf<InvalidOperationException>(), "the fault is logged");
        });
    }

    [Test]
    public async Task AnAnswerOtherwiseThanDeclaredIsAFailureTest()
    {
        Register("count", "{ \"type\": \"object\" }", _ => JsonSerializer.SerializeToElement(new { count = "three" }),
            output: """{ "type": "object", "properties": { "count": { "type": "integer" } }, "required": ["count"] }""");

        var result = await Dispatcher().InvokeAsync(Call("count", "{ }"), CancellationToken.None);

        Assert.That((result.Status, result.Code, result.Message), Is.EqualTo((IntelligenceToolStatus.Failed, IntelligenceToolDispatcher.INVALID_ANSWER,
            "the answer of 'count' is not what the tool declares: the answer's 'count' is a string; it takes an integer")));
    }

    [Test]
    public void ACancelledCallIsCancelledTest()
    {
        var started = new TaskCompletionSource();
        m_registry.Register(new IntelligenceToolContribution(new IntelligenceToolDefinition { Name = "wait" },
            new IntelligenceToolHandlerJson(async (_, ct) =>
            {
                started.SetResult();
                await Task.Delay(Timeout.Infinite, ct);
                return Ok();
            })));
        using var cancellation = new CancellationTokenSource();

        var call = Dispatcher().InvokeAsync(Call("wait", "{ }"), cancellation.Token).AsTask();
        started.Task.Wait(TimeSpan.FromSeconds(5));
        cancellation.Cancel();

        Assert.That(async () => await call, Throws.InstanceOf<OperationCanceledException>());
    }

    [Test]
    public async Task ACancellationNotTheCallersIsAFaultTest()
    {
        Register("run", RUN_SCHEMA, _ => throw new TaskCanceledException("an HTTP client's timeout"));

        var result = await Dispatcher().InvokeAsync(Call("run", """{ "spec": "a.json" }"""), CancellationToken.None);

        Assert.That(result.Status, Is.EqualTo(IntelligenceToolStatus.Failed));
    }

    [Test]
    public async Task TheStepsOfACallReachTheCallerInOrderTest()
    {
        var steps = new List<IntelligenceToolStep>();
        m_registry.Register(new IntelligenceToolContribution(new IntelligenceToolDefinition { Name = "long" },
            new IntelligenceToolHandlerJson((_, progress, _) =>
            {
                progress?.Report(new IntelligenceToolStep("uploading", 0.5));
                progress?.Report(new IntelligenceToolStep("running", 0.9));
                return Task.FromResult(Ok());
            })));

        await Dispatcher().InvokeAsync(new IntelligenceToolInvocation("long", default) { Progress = new Collecting(steps) }, CancellationToken.None);

        Assert.That(steps.Select(step => step.Words), Is.EqualTo(new[] { "uploading", "running" }));
    }

    [Test]
    public async Task AHandlerOfItsOwnThatRefusesByThrowingIsARefusalTest()
    {
        m_registry.Register(new IntelligenceToolContribution(new IntelligenceToolDefinition { Name = "own" }, new Throwing()));

        var result = await Dispatcher().InvokeAsync(Call("own", "{ }"), CancellationToken.None);

        Assert.That((result.Status, result.Message), Is.EqualTo((IntelligenceToolStatus.Refused, "not today")));
    }

    #endregion

    #region Fail-Closed Tests

    [Test]
    public async Task ADecisionNotKnownOrNoneRunsNothingTest()
    {
        Register("run", RUN_SCHEMA, _ => Ok());

        var unknown = await Dispatcher(new Deciding(new IntelligenceToolDecision { Kind = (IntelligenceToolDecisionKind)99 }))
            .InvokeAsync(Call("run", """{ "spec": "a.json" }"""), CancellationToken.None);
        var none = await Dispatcher(new Deciding(null!)).InvokeAsync(Call("run", """{ "spec": "a.json" }"""), CancellationToken.None);

        Assert.That(new[] { unknown.Status, none.Status }, Is.All.EqualTo(IntelligenceToolStatus.Refused));
        Assert.That(m_ran, Is.Empty);
    }

    [Test]
    public async Task APolicyThatFailsRunsNothingAndSaysSoTest()
    {
        Register("run", RUN_SCHEMA, _ => Ok());
        var logger = new Recording();

        var result = await Dispatcher(new FailingPolicy(), logger).InvokeAsync(Call("run", """{ "spec": "a.json" }"""), CancellationToken.None);

        Assert.That((result.Status, result.Code), Is.EqualTo((IntelligenceToolStatus.Failed, IntelligenceToolDispatcher.DISPATCH_FAULT)));
        Assert.That(result.Message, Does.Not.Contain("policy store"), "the exception's words stay in the log");
        Assert.That(m_ran, Is.Empty);
        Assert.That(logger.Exceptions, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task AnAnswerDeclaredButNotJsonIsAFailureTest()
    {
        m_registry.Register(new IntelligenceToolContribution(new IntelligenceToolDefinition { Name = "say", OutputSchema = """{ "type": "string" }""" },
            new Answering(IntelligenceToolResult.Succeeded("hello"))));

        var result = await Dispatcher().InvokeAsync(Call("say", "{ }"), CancellationToken.None);

        Assert.That((result.Status, result.Code), Is.EqualTo((IntelligenceToolStatus.Failed, IntelligenceToolDispatcher.INVALID_ANSWER)));
        Assert.That(result.Message, Does.EndWith("the answer is not JSON"));
    }

    [Test]
    public async Task AResultTheHandlerKeepsIsNeverChangedTest()
    {
        var kept = IntelligenceToolResult.Succeeded("same");
        m_registry.Register(new IntelligenceToolContribution(new IntelligenceToolDefinition { Name = "kept" }, new Answering(kept)));

        var result = await Dispatcher().InvokeAsync(Call("kept", "{ }"), CancellationToken.None);

        Assert.That(result.Tool, Is.EqualTo("kept"));
        Assert.That((kept.Tool, kept.InvocationId), Is.EqualTo((string.Empty, Guid.Empty)));
    }

    [Test]
    public async Task AStepSaidAfterTheAnswerIsDroppedTest()
    {
        IProgress<IntelligenceToolStep>? kept = null;
        var steps = new List<IntelligenceToolStep>();
        m_registry.Register(new IntelligenceToolContribution(new IntelligenceToolDefinition { Name = "late" },
            new IntelligenceToolHandlerJson((_, progress, _) =>
            {
                kept = progress;
                progress?.Report(new IntelligenceToolStep("running"));
                return Task.FromResult(Ok());
            })));

        await Dispatcher().InvokeAsync(new IntelligenceToolInvocation("late", default) { Progress = new Collecting(steps) }, CancellationToken.None);
        kept?.Report(new IntelligenceToolStep("too late"));

        Assert.That(steps.Select(step => step.Words), Is.EqualTo(new[] { "running" }));
    }

    #endregion

    #region Checked Arguments Tests

    [Test]
    public async Task TheToolRunsWithTheArgumentsAsCheckedTest()
    {
        Register("run", RUN_SCHEMA, _ => Ok());

        var result = await Dispatcher().InvokeAsync(Call("run", """{ "spec": "a.json", "waitSeconds": null, "extra": null }"""), CancellationToken.None);

        Assert.That(result.Status, Is.EqualTo(IntelligenceToolStatus.Succeeded));
        Assert.That(m_ran[0].GetRawText(), Is.EqualTo("""{"spec":"a.json"}"""), "a member sent as null never reaches the tool");
    }

    [Test]
    public async Task NoArgumentsAreAnEmptyObjectToTheToolTest()
    {
        Register("ping", "{ \"type\": \"object\" }", _ => Ok());

        var result = await Dispatcher().InvokeAsync(new IntelligenceToolInvocation("ping", default) { Origin = "test" }, CancellationToken.None);

        Assert.That(result.Status, Is.EqualTo(IntelligenceToolStatus.Succeeded));
        Assert.That(m_ran[0].ValueKind, Is.EqualTo(JsonValueKind.Object));
    }

    [Test]
    public async Task NoArgumentsAreHeldToWhatTheSchemaSaysOfTheWholeTest()
    {
        Register("mode", """{ "type": "object", "enum": [ { "mode": "fast" } ] }""", _ => Ok());

        var result = await Dispatcher().InvokeAsync(new IntelligenceToolInvocation("mode", default) { Origin = "test" }, CancellationToken.None);

        Assert.That((result.Status, result.Message), Is.EqualTo((IntelligenceToolStatus.InvalidArguments, "the arguments are none of the objects the tool takes")));
        Assert.That(m_ran, Is.Empty);
    }

    [Test]
    public async Task ThePolicyDecidesOnTheArgumentsAsCheckedTest()
    {
        Register("run", RUN_SCHEMA, _ => Ok());
        var policy = new RecordingPolicy();

        await Dispatcher(policy).InvokeAsync(Call("run", """{ "spec": "a.json", "waitSeconds": null }"""), CancellationToken.None);

        Assert.That(policy.Arguments.Single().GetRawText(), Is.EqualTo("""{"spec":"a.json"}"""));
    }

    #endregion

    #region Declared Answer Tests

    [TestCase(true)]
    [TestCase(false)]
    public async Task AnAnswerWithMoreThanItsDeclaredValueIsAFailureTest(bool isSecondJson)
    {
        var extra = isSecondJson ? (IntelligenceToolPart)new IntelligenceToolJsonPart(JsonSerializer.SerializeToElement(new { count = "many" })) : new IntelligenceToolTextPart("and more");
        var result = new IntelligenceToolResult { Status = IntelligenceToolStatus.Succeeded, Parts = [new IntelligenceToolJsonPart(JsonSerializer.SerializeToElement(new { count = 3 })), extra] };
        m_registry.Register(new IntelligenceToolContribution(
            new IntelligenceToolDefinition { Owner = "test", Name = "count", OutputSchema = """{ "type": "object", "properties": { "count": { "type": "integer" } } }""" },
            new Answering(result)));

        var answered = await Dispatcher().InvokeAsync(Call("count", "{ }"), CancellationToken.None);

        Assert.That((answered.Status, answered.Code), Is.EqualTo((IntelligenceToolStatus.Failed, IntelligenceToolDispatcher.INVALID_ANSWER)));
        Assert.That(answered.Message, Does.EndWith("the answer has 2 parts; the tool declares one JSON value, with images beside it at most"));
    }

    [TestCase("3", IntelligenceToolStatus.Succeeded)]
    [TestCase("\"many\"", IntelligenceToolStatus.Failed)]
    public async Task AnImageStandsBesideTheDeclaredValueTest(string count, IntelligenceToolStatus status)
    {
        var image = new IntelligenceToolImagePart([1, 2], "image/png", "A chart");
        m_registry.Register(new IntelligenceToolContribution(
            new IntelligenceToolDefinition { Owner = "test", Name = "count", OutputSchema = """{ "type": "object", "properties": { "count": { "type": "integer" } } }""" },
            new IntelligenceToolHandlerResult((_, _) => Task.FromResult(
                IntelligenceToolResult.Succeeded([image, new IntelligenceToolJsonPart(JsonSerializer.Deserialize<JsonElement>($$"""{ "count": {{count}} }"""))])))));

        var answered = await Dispatcher().InvokeAsync(Call("count", "{ }"), CancellationToken.None);

        Assert.That(answered.Status, Is.EqualTo(status), answered.Message);
        if (answered.IsSucceeded)
            Assert.That(answered.Parts[0].Is(image), Is.True);
    }

    [Test]
    public async Task AnImageAloneIsNotTheDeclaredValueTest()
    {
        m_registry.Register(new IntelligenceToolContribution(
            new IntelligenceToolDefinition { Owner = "test", Name = "count", OutputSchema = """{ "type": "object" }""" },
            new IntelligenceToolHandlerResult((_, _) => Task.FromResult(IntelligenceToolResult.Succeeded([new IntelligenceToolImagePart([1], "image/png", "A chart")])))));

        var answered = await Dispatcher().InvokeAsync(Call("count", "{ }"), CancellationToken.None);

        Assert.That((answered.Status, answered.Code), Is.EqualTo((IntelligenceToolStatus.Failed, IntelligenceToolDispatcher.INVALID_ANSWER)));
    }

    [Test]
    public async Task ADeclaredAnswerTooLongIsAFailureTest()
    {
        Register("say", "{ \"type\": \"object\" }", _ => JsonSerializer.SerializeToElement(new string('a', IntelligenceToolSchema.MAXIMUM_LENGTH)),
            output: """{ "type": "string" }""");

        var result = await Dispatcher().InvokeAsync(Call("say", "{ }"), CancellationToken.None);

        Assert.That((result.Status, result.Code), Is.EqualTo((IntelligenceToolStatus.Failed, IntelligenceToolDispatcher.INVALID_ANSWER)));
        Assert.That(result.Message, Does.EndWith($"the answer is longer than {IntelligenceToolSchema.MAXIMUM_LENGTH:N0} characters"));
    }

    #endregion

    #region Tools

    private IntelligenceToolDispatcher Dispatcher(IIntelligenceToolPolicy? policy = null, ILogger? logger = null)
    {
        return new IntelligenceToolDispatcher(m_registry, policy, logger: logger);
    }

    private void Register(string name, string schema, Func<JsonElement, JsonElement> answer, string? output = null)
    {
        m_registry.Register(new IntelligenceToolContribution(
            new IntelligenceToolDefinition { Owner = "test", Name = name, InputSchema = schema, OutputSchema = output },
            new IntelligenceToolHandlerJson((arguments, _) =>
            {
                m_ran.Add(arguments);
                return Task.FromResult(answer(arguments));
            })));
    }

    private static IntelligenceToolInvocation Call(string name, string arguments)
    {
        using var document = JsonDocument.Parse(arguments);
        return new IntelligenceToolInvocation(name, document.RootElement) { Origin = "test" };
    }

    private static JsonElement Ok()
    {
        return JsonSerializer.SerializeToElement(new { ok = true });
    }

    #endregion

    #region Nested

    private sealed class Deciding(IntelligenceToolDecision decision) : IIntelligenceToolPolicy
    {
        public List<IntelligenceToolCatalogEntry> Asked { get; } = [];

        public ValueTask<IntelligenceToolDecision> DecideAsync(IntelligenceToolCatalogEntry tool, IntelligenceToolInvocation invocation, CancellationToken cancellationToken)
        {
            Asked.Add(tool);
            return new ValueTask<IntelligenceToolDecision>(decision);
        }
    }

    private sealed class RecordingPolicy : IIntelligenceToolPolicy
    {
        public List<JsonElement> Arguments { get; } = [];

        public ValueTask<IntelligenceToolDecision> DecideAsync(IntelligenceToolCatalogEntry tool, IntelligenceToolInvocation invocation, CancellationToken cancellationToken)
        {
            Arguments.Add(invocation.Arguments.Clone());
            return new ValueTask<IntelligenceToolDecision>(IntelligenceToolDecision.ALLOW);
        }
    }

    private sealed class Throwing : IIntelligenceToolHandler
    {
        public ValueTask<IntelligenceToolResult> InvokeAsync(IntelligenceToolInvocation invocation, CancellationToken cancellationToken)
        {
            throw new IntelligenceToolRefusedException("not today");
        }
    }

    private sealed class FailingPolicy : IIntelligenceToolPolicy
    {
        public ValueTask<IntelligenceToolDecision> DecideAsync(IntelligenceToolCatalogEntry tool, IntelligenceToolInvocation invocation, CancellationToken cancellationToken)
        {
            throw new InvalidOperationException("the policy store is down");
        }
    }

    private sealed class Answering(IntelligenceToolResult result) : IIntelligenceToolHandler
    {
        public ValueTask<IntelligenceToolResult> InvokeAsync(IntelligenceToolInvocation invocation, CancellationToken cancellationToken)
        {
            return new ValueTask<IntelligenceToolResult>(result);
        }
    }

    private sealed class Collecting(List<IntelligenceToolStep> steps) : IProgress<IntelligenceToolStep>
    {
        public void Report(IntelligenceToolStep value)
        {
            steps.Add(value);
        }
    }

    private sealed class Recording : ILogger
    {
        public List<Exception> Exceptions { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (exception != null)
                Exceptions.Add(exception);
        }
    }

    #endregion
}
