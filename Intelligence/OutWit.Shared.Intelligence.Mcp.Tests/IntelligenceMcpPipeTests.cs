using System.Diagnostics;
using System.IO.Pipelines;
using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using OutWit.Shared.Intelligence.Mcp.Model;
using OutWit.Shared.Intelligence.Tools.Model;

namespace OutWit.Shared.Intelligence.Mcp.Tests;

/// <summary>
/// The way into an application that is already open: the agent's streams, the bridge, the pipe, the listener in the window
/// and its server, all of it as it runs, but in one process.
/// </summary>
[TestFixture]
public class IntelligenceMcpPipeTests : IntelligenceMcpTestsBase
{
    #region Constants

    private static readonly TimeSpan RETRY = TimeSpan.FromMilliseconds(100);

    #endregion

    #region Fields

    private readonly List<(CancellationTokenSource Close, Task Listening)> m_windows = [];

    private string m_program = null!;

    #endregion

    #region Initialization

    [SetUp]
    public void Setup()
    {
        m_program = $"Reports {Guid.NewGuid():N}";
    }

    [TearDown]
    public async Task TearDown()
    {
        foreach (var window in m_windows)
        {
            await window.Close.CancelAsync();
            await window.Listening.WaitAsync(SOON);
            window.Close.Dispose();
        }

        m_windows.Clear();
    }

    #endregion

    #region Session Tests

    [Test]
    public async Task AnAgentCallsTheToolsOfTheOpenWindowTest()
    {
        Tool("it");
        await OpenAsync();
        var agent = await ArriveAsync();

        var tools = await agent.Client.ListToolsAsync();
        var answer = await agent.Client.CallToolAsync("it");

        Assert.That(tools.Select(tool => tool.Name), Is.EqualTo(new[] { "it" }));
        Assert.That(Text(answer), Is.EqualTo("it ran"));
        Assert.That(Seen.Single().Caller, Is.EqualTo("outside-agent"));

        await agent.LeaveAsync();
        Assert.That(await agent.Bridge.WaitAsync(SOON), Is.EqualTo(IntelligenceMcpBridgeEnding.AgentLeft));
    }

    [Test]
    public async Task SeveralAgentsAreServedAtOnceTest()
    {
        var together = new Barrier(3);
        Tool("meet", (_, _) => Task.Run(() => IntelligenceToolResult.Succeeded(together.SignalAndWait(SOON) ? "met" : "alone")));
        await OpenAsync();
        var agents = await Task.WhenAll(ArriveAsync(), ArriveAsync(), ArriveAsync());

        var answers = await Task.WhenAll(agents.Select(agent => agent.Client.CallToolAsync("meet").AsTask()));

        Assert.That(answers.Select(Text), Is.All.EqualTo("met"));
        Assert.That(Seen.Select(call => call.SessionId).Distinct().Count(), Is.EqualTo(3));
    }

    [Test]
    public async Task AnAnswerOnItsWayReachesAnAgentThatSaysNoMoreTest()
    {
        var large = new string('x', 3_000_000);
        Tool("slow", async (_, ct) =>
        {
            await Task.Delay(300, ct);
            return IntelligenceToolResult.Succeeded(large);
        });
        await OpenAsync();

        var (ending, lines) = await ScriptAsync("""{"name":"slow","arguments":{}}""");

        using var answer = JsonDocument.Parse(lines[^1]);
        Assert.That(ending, Is.EqualTo(IntelligenceMcpBridgeEnding.AgentLeft));
        Assert.That(answer.RootElement.GetProperty("id").GetInt32(), Is.EqualTo(2));
        Assert.That(answer.RootElement.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString(), Has.Length.EqualTo(large.Length));
    }

    [Test]
    public async Task EveryStepIsSentInOrderAndBeforeTheAnswerTest()
    {
        const int STEPS = 300;
        Tool("long", (call, _) =>
        {
            for (var step = 1; step <= STEPS; step++)
                call.Progress!.Report(new IntelligenceToolStep($"step {step}"));

            return Task.FromResult(IntelligenceToolResult.Succeeded("done"));
        });
        await OpenAsync();

        var (_, lines) = await ScriptAsync("""{"name":"long","arguments":{},"_meta":{"progressToken":"p"}}""");

        var told = lines.Skip(1).Select(line => Element(line)).ToList();
        Assert.That(told, Has.Count.EqualTo(STEPS + 1));
        Assert.That(told.Take(STEPS).Select(line => line.GetProperty("params").GetProperty("message").GetString()), Is.EqualTo(Enumerable.Range(1, STEPS).Select(step => $"step {step}")));
        Assert.That(told[^1].TryGetProperty("result", out _), Is.True, "the answer is the last word of a call");
    }

    [Test]
    public async Task ACancelledCallAndASubscriptionAreNotWaitedForTest()
    {
        var begun = new TaskCompletionSource();
        Tool("endless", async (_, ct) =>
        {
            begun.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return IntelligenceToolResult.Succeeded("never");
        });
        await OpenAsync();
        var agent = await ArriveAsync();
        await SubscribeAsync(agent.Client);
        using var cancel = new CancellationTokenSource();
        var call = agent.Client.CallToolAsync("endless", cancellationToken: cancel.Token).AsTask();
        await begun.Task.WaitAsync(SOON);
        await cancel.CancelAsync();
        Assert.That(async () => await call, Throws.InstanceOf<OperationCanceledException>());
        await Task.Delay(200);
        var watch = Stopwatch.StartNew();

        await agent.LeaveAsync();
        await agent.Bridge.WaitAsync(SOON);

        Assert.That(agent.Client.NegotiatedProtocolVersion, Is.EqualTo("2026-07-28"));
        Assert.That(watch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(2)), "the grace is five seconds");
    }

    [Test]
    public async Task ACallThatDoesNotEndIsCancelledAfterTheGraceTest()
    {
        var (begun, cancelled) = (new TaskCompletionSource(), new TaskCompletionSource());
        Tool("endless", async (_, ct) =>
        {
            await using var registration = ct.Register(() => cancelled.TrySetResult());
            begun.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return IntelligenceToolResult.Succeeded("never");
        });
        await OpenAsync(new IntelligenceMcpServerOptions { Name = "reports", Grace = TimeSpan.FromMilliseconds(500) });
        var agent = await ArriveAsync();
        _ = agent.Client.CallToolAsync("endless").AsTask().ContinueWith(_ => { }, TaskScheduler.Default);
        await begun.Task.WaitAsync(SOON);

        await agent.LeaveAsync();
        await Task.Delay(150);
        var isLetGoOn = !cancelled.Task.IsCompleted;

        await cancelled.Task.WaitAsync(SOON);
        Assert.That(isLetGoOn, Is.True);
        Assert.That(await agent.Bridge.WaitAsync(SOON), Is.EqualTo(IntelligenceMcpBridgeEnding.AgentLeft));
    }

    [Test]
    public async Task AWindowThatClosesLetsItsAgentsGoTest()
    {
        Tool("it");
        var window = await OpenAsync();
        var agent = await ArriveAsync();
        await agent.Client.ListToolsAsync();

        await window.Close.CancelAsync();

        await window.Listening.WaitAsync(SOON);
        Assert.That(await agent.Bridge.WaitAsync(SOON), Is.EqualTo(IntelligenceMcpBridgeEnding.ProgramLeft));
        Assert.That(window.Listener.IsListening, Is.False);
    }

    [Test]
    public async Task AnAgentKilledLeavesTheWindowListeningTest()
    {
        Tool("it");
        await OpenAsync();
        for (var agent = 0; agent < 3; agent++)
        {
            // Connected and gone without a word, as a process that is killed.
            await using var pipe = new NamedPipeClientStream(".", IntelligenceMcpPipe.NameOf(m_program), PipeDirection.InOut, IntelligenceMcpPipe.OPTIONS);
            await pipe.ConnectAsync(SOON, CancellationToken.None);
        }

        var next = await ArriveAsync();

        Assert.That(Text(await next.Client.CallToolAsync("it")), Is.EqualTo("it ran"));
    }

    #endregion

    #region Door Tests

    [Test]
    public async Task WithNoWindowOpenNothingIsReadFromTheAgentTest()
    {
        var input = new MemoryStream([1, 2, 3]);
        var watch = Stopwatch.StartNew();

        var ending = await new IntelligenceMcpBridge(m_program) { Wait = TimeSpan.FromMilliseconds(300) }.RunAsync(input, new MemoryStream(), CancellationToken.None).WaitAsync(SOON);

        Assert.That(ending, Is.EqualTo(IntelligenceMcpBridgeEnding.NotRunning));
        Assert.That(input.Position, Is.Zero, "the host may still serve the agent itself");
        Assert.That(watch.Elapsed, Is.GreaterThan(TimeSpan.FromMilliseconds(250)));
    }

    [Test]
    public async Task AnAgentWaitsForAWindowThatIsBeingOpenedTest()
    {
        Tool("it");
        var arriving = ArriveAsync();
        await Task.Delay(300);

        await OpenAsync();

        Assert.That(Text(await (await arriving.WaitAsync(SOON)).Client.CallToolAsync("it")), Is.EqualTo("it ran"));
    }

    [Test]
    public async Task AnotherWindowTakesOverOnlyWhenTheFirstClosesTest()
    {
        Tool("it");
        var first = await OpenAsync();
        var second = Open();
        for (var agent = 0; agent < 4; agent++)
            await (await ArriveAsync()).LeaveAsync();

        await Task.Delay(RETRY * 5);
        var isPushedIn = second.Listener.IsListening;
        await first.Close.CancelAsync();
        await first.Listening.WaitAsync(SOON);
        await WaitAsync(() => second.Listener.IsListening);
        var late = await ArriveAsync();

        Assert.That(isPushedIn, Is.False);
        Assert.That(Text(await late.Client.CallToolAsync("it")), Is.EqualTo("it ran"));
    }

    [Test]
    public async Task ProgramsAndProfilesDoNotMeetTest()
    {
        await OpenAsync();

        var ending = await new IntelligenceMcpBridge(m_program + " (test)") { Wait = TimeSpan.FromMilliseconds(200) }.RunAsync(new MemoryStream(), new MemoryStream(), CancellationToken.None);

        Assert.That(ending, Is.EqualTo(IntelligenceMcpBridgeEnding.NotRunning));
    }

    [Test]
    public void TheNameIsShortAndSaysWhoseItIsTest()
    {
        var name = IntelligenceMcpPipe.NameOf("Отчёты / Reports & Charts, the whole of them");

        Assert.That(name, Does.Match("^reportschartsthewhol-mcp-[0-9a-f]{12}$"));
        Assert.That(name, Is.EqualTo(IntelligenceMcpPipe.NameOf("Отчёты / Reports & Charts, the whole of them")));
        Assert.That(name, Is.Not.EqualTo(IntelligenceMcpPipe.NameOf("Reports & Charts, the whole of them")));
    }

    // Elsewhere the pipe is a file, whose rights the runtime sets.
    [Test, Platform("Win"), SupportedOSPlatform("windows")]
    public async Task OnlyTheSameUserOpensThePipeTest()
    {
        await OpenAsync();
        await using var pipe = new NamedPipeClientStream(".", IntelligenceMcpPipe.NameOf(m_program), PipeDirection.InOut, System.IO.Pipes.PipeOptions.Asynchronous);
        await pipe.ConnectAsync(SOON, CancellationToken.None);

        var rules = pipe.GetAccessControl().GetAccessRules(true, true, typeof(SecurityIdentifier));

        using var user = WindowsIdentity.GetCurrent();
        Assert.That(rules.Cast<PipeAccessRule>().Select(rule => rule.IdentityReference), Is.All.EqualTo(user.Owner).Or.All.EqualTo(user.User));
        Assert.That(rules, Is.Not.Empty);
    }

    #endregion

    #region Tools

    private (IntelligenceMcpListener Listener, CancellationTokenSource Close, Task Listening) Open(IntelligenceMcpServerOptions? options = null)
    {
        var listener = new IntelligenceMcpListener(Server(options), m_program) { Retry = RETRY };
        var close = new CancellationTokenSource();
        var listening = Task.Run(() => listener.RunAsync(close.Token));
        m_windows.Add((close, listening));
        return (listener, close, listening);
    }

    private async Task<(IntelligenceMcpListener Listener, CancellationTokenSource Close, Task Listening)> OpenAsync(IntelligenceMcpServerOptions? options = null)
    {
        var window = Open(options);
        await WaitAsync(() => window.Listener.IsListening);
        return window;
    }

    // A script: it writes everything it has to say, closes its input and reads what comes.
    private async Task<(IntelligenceMcpBridgeEnding Ending, string[] Lines)> ScriptAsync(string call)
    {
        var requests = string.Join("\n",
            """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-11-25","capabilities":{},"clientInfo":{"name":"script","version":"1"}}}""",
            """{"jsonrpc":"2.0","method":"notifications/initialized"}""",
            $$"""{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{{call}}}""");
        var output = new MemoryStream();
        var ending = await new IntelligenceMcpBridge(m_program).RunAsync(new MemoryStream(Encoding.UTF8.GetBytes(requests)), output, CancellationToken.None).WaitAsync(SOON);
        return (ending, Encoding.UTF8.GetString(output.ToArray()).Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }

    private async Task<(McpClient Client, Task<IntelligenceMcpBridgeEnding> Bridge, Func<Task> LeaveAsync)> ArriveAsync()
    {
        var (input, output) = (new Pipe(), new Pipe());
        var bridge = Task.Run(async () =>
        {
            var ending = await new IntelligenceMcpBridge(m_program).RunAsync(input.Reader.AsStream(), output.Writer.AsStream(), CancellationToken.None);
            await output.Writer.CompleteAsync();
            return ending;
        });
        var client = await McpClient.CreateAsync(new StreamClientTransport(input.Writer.AsStream(), output.Reader.AsStream()),
            new McpClientOptions { ClientInfo = new Implementation { Name = "outside-agent", Version = "1.0" } });
        return (client, bridge, async () => await input.Writer.CompleteAsync());
    }

    #endregion
}
