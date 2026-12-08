using System.Text.Json;
using Microsoft.Extensions.Logging;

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

    private sealed class Throwing : IIntelligenceToolHandler
    {
        public ValueTask<IntelligenceToolResult> InvokeAsync(IntelligenceToolInvocation invocation, CancellationToken cancellationToken)
        {
            throw new IntelligenceToolRefusedException("not today");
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
