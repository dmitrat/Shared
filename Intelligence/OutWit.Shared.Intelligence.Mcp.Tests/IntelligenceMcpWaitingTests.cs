using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using OutWit.Shared.Intelligence.Mcp.Model;
using OutWit.Shared.Intelligence.Mcp.Tests.Fakes;
using OutWit.Shared.Intelligence.Tools.Model;

namespace OutWit.Shared.Intelligence.Mcp.Tests;

/// <summary>
/// A bridge that stays when the program is not open: agents start their servers once, when they start themselves.
/// </summary>
[TestFixture]
public class IntelligenceMcpWaitingTests : IntelligenceMcpPipeTestsBase
{
    #region Constants

    private const string CLOSED = "Open Reports, then ask again.";

    private const string OTHER_RIGHTS = "Reports runs as an administrator.";

    private const string LIST = """{"jsonrpc":"2.0","id":ID,"method":"tools/list"}""";

    private const string CALL = """{"jsonrpc":"2.0","id":ID,"method":"tools/call","params":{"name":"NAME","arguments":{}}}""";

    #endregion

    #region Coming Tests

    [TestCase(null)]
    [TestCase("2025-11-25")]
    public async Task AnAgentThatCameBeforeTheProgramGetsItsToolsTest(string? revision)
    {
        Tool("it");
        var agent = await ArriveAsync(Bridge(), revision);
        var told = await ListenAsync(agent.Client);
        var before = await agent.Client.ListToolsAsync();
        var refused = await agent.Client.CallToolAsync("it");

        await OpenAsync();
        await WaitAsync(() => told.Count > 0);
        var after = await agent.Client.ListToolsAsync();
        var answer = await agent.Client.CallToolAsync("it");

        Assert.That(before, Is.Empty);
        Assert.That((refused.IsError, Text(refused)), Is.EqualTo(((bool?)true, CLOSED)));
        Assert.That(after.Select(tool => tool.Name), Is.EqualTo(new[] { "it" }));
        Assert.That(Text(answer), Is.EqualTo("it ran"));
        Assert.That(Seen.Single().Caller, Is.EqualTo("outside-agent"), "the program is told who came");
        Assert.That((agent.Client.ServerInfo?.Name, agent.Client.ServerInstructions), Is.EqualTo(("reports", "Of the bridge.")));

        await agent.LeaveAsync();
        Assert.That(await agent.Bridge.WaitAsync(SOON), Is.EqualTo(IntelligenceMcpBridgeEnding.AgentLeft));
    }

    [TestCase(null)]
    [TestCase("2025-11-25")]
    public async Task AProgramThatClosesAndComesBackIsFoundAgainTest(string? revision)
    {
        Tool("it");
        var first = await OpenAsync();
        var agent = await ArriveAsync(Bridge(), revision);
        var told = await ListenAsync(agent.Client);
        var open = await agent.Client.ListToolsAsync();

        await first.Close.CancelAsync();
        await WaitAsync(() => told.Count == 1);
        var closed = await agent.Client.ListToolsAsync();
        var refused = await agent.Client.CallToolAsync("it");
        await OpenAsync();
        await WaitAsync(() => told.Count == 2);
        var answer = await agent.Client.CallToolAsync("it");
        await Task.Delay(500);

        Assert.That((open.Count, closed.Count), Is.EqualTo((1, 0)));
        Assert.That(Text(refused), Is.EqualTo(CLOSED));
        Assert.That(Text(answer), Is.EqualTo("it ran"));
        Assert.That(told, Has.Count.EqualTo(2), "once for the leaving, once for the coming back");
    }

    [TestCase(null)]
    [TestCase("2025-11-25")]
    public async Task TheOpenProgramSpeaksForItselfTest(string? revision)
    {
        Tool("it");
        await OpenAsync(new IntelligenceMcpServerOptions { Name = "reports", Instructions = "Of the program." });
        var agent = await ArriveAsync(Bridge(), revision);
        var told = await ListenAsync(agent.Client);
        await agent.Client.ListToolsAsync();

        Tool("another");
        await WaitAsync(() => told.Count > 0);
        await Task.Delay(500);
        var tools = await agent.Client.ListToolsAsync();

        Assert.That(agent.Client.ServerInstructions, Is.EqualTo("Of the program."));
        Assert.That(tools, Has.Count.EqualTo(2));
        Assert.That(told, Has.Count.EqualTo(1), "a change in the program is told by the program");
    }

    [TestCase(null)]
    [TestCase("2025-11-25")]
    public async Task AChangeInAProgramThatCameLaterIsToldTest(string? revision)
    {
        Tool("it");
        var agent = await ArriveAsync(Bridge(), revision);
        var told = await ListenAsync(agent.Client);
        await OpenAsync();
        await WaitAsync(() => told.Count == 1);

        Tool("another");
        await WaitAsync(() => told.Count == 2);
        await Task.Delay(300);

        Assert.That(await agent.Client.ListToolsAsync(), Has.Count.EqualTo(2));
        Assert.That(told, Has.Count.EqualTo(2), "the program was told what the agent had subscribed to");
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task ASubscriptionIsAcknowledgedOnceTest(bool isProgramThere)
    {
        Tool("it");
        if (isProgramThere)
            await OpenAsync();

        var agent = await ArriveAsync(Bridge());
        var acknowledged = 0;
        agent.Client.RegisterNotificationHandler(NotificationMethods.SubscriptionsAcknowledgedNotification, (_, _) =>
        {
            Interlocked.Increment(ref acknowledged);
            return ValueTask.CompletedTask;
        });
        var told = await ListenAsync(agent.Client);
        if (!isProgramThere)
        {
            await OpenAsync();
            await WaitAsync(() => told.Count == 1);
        }

        await Task.Delay(300);

        Assert.That(Volatile.Read(ref acknowledged), Is.EqualTo(1));
    }

    [Test]
    public async Task EveryRequestIsAnsweredOnceTest()
    {
        Tool("it");
        var agent = new RawAgent(Bridge());
        await agent.GreetAsync();
        await agent.SendAsync(LIST.Replace("ID", "2"));
        await WaitAsync(() => agent.AnswersTo(2).Count > 0);
        var window = await OpenAsync();
        await WaitAsync(() => agent.Told(NotificationMethods.ToolListChangedNotification) == 1);
        await agent.SendAsync(LIST.Replace("ID", "3"), CALL.Replace("ID", "4").Replace("NAME", "it"));
        await WaitAsync(() => agent.AnswersTo(4).Count > 0);
        await window.Close.CancelAsync();
        await WaitAsync(() => agent.Told(NotificationMethods.ToolListChangedNotification) == 2);
        await agent.SendAsync(LIST.Replace("ID", "5"));
        await agent.LeaveAsync();

        Assert.That(Enumerable.Range(1, 5).Select(id => agent.AnswersTo(id).Count), Is.All.EqualTo(1));
        Assert.That(agent.Said, Has.Count.EqualTo(7), "five answers and word of two changes: what the bridge said to the program is not the agent's to hear");
        Assert.That(agent.AnswersTo(1)[0].GetProperty("result").GetProperty("protocolVersion").GetString(), Is.EqualTo("2025-06-18"));
        Assert.That(new[] { 2, 3, 5 }.Select(id => agent.AnswersTo(id)[0].GetProperty("result").GetProperty("tools").GetArrayLength()), Is.EqualTo(new[] { 0, 1, 0 }));
        Assert.That(await agent.Bridge, Is.EqualTo(IntelligenceMcpBridgeEnding.AgentLeft));
    }

    #endregion

    #region Leaving Tests

    [TestCase(null)]
    [TestCase("2025-11-25")]
    public async Task ACallTheProgramDidNotAnswerIsAnsweredTest(string? revision)
    {
        var begun = new TaskCompletionSource();
        Tool("endless", async (_, ct) =>
        {
            begun.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return IntelligenceToolResult.Succeeded("never");
        });
        var window = await OpenAsync(new IntelligenceMcpServerOptions { Name = "reports", Grace = TimeSpan.FromMilliseconds(200) });
        var agent = await ArriveAsync(Bridge(), revision);
        var call = agent.Client.CallToolAsync("endless").AsTask();
        await begun.Task.WaitAsync(SOON);

        await window.Close.CancelAsync();
        var answer = await call.WaitAsync(SOON);
        var next = await agent.Client.CallToolAsync("endless");

        Assert.That((answer.IsError, Text(answer)), Is.EqualTo(((bool?)true, IntelligenceMcpAbsence.INTERRUPTED)), "it may have been carried out");
        Assert.That(Text(next), Is.EqualTo(CLOSED), "this one was not");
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
        var agent = new RawAgent(Bridge());
        await agent.GreetAsync();
        await agent.SendAsync(CALL.Replace("ID", "2").Replace("NAME", "slow"));

        await agent.LeaveAsync();

        Assert.That(agent.AnswersTo(2).Single().GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString(), Has.Length.EqualTo(large.Length));
        Assert.That(await agent.Bridge.WaitAsync(SOON), Is.EqualTo(IntelligenceMcpBridgeEnding.AgentLeft));
    }

    [Test]
    public async Task AScriptIsAnsweredWithNoProgramThereTest()
    {
        var lines = string.Join("\n", """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-11-25","capabilities":{},"clientInfo":{"name":"script","version":"1"}}}""",
            """{"jsonrpc":"2.0","method":"notifications/initialized"}""", "no message at all", CALL.Replace("ID", "2").Replace("NAME", "it"));
        var output = new MemoryStream();

        var ending = await Bridge().RunAsync(new MemoryStream(Encoding.UTF8.GetBytes(lines)), output, CancellationToken.None).WaitAsync(SOON);

        var said = Encoding.UTF8.GetString(output.ToArray()).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(Element).ToList();
        Assert.That(ending, Is.EqualTo(IntelligenceMcpBridgeEnding.AgentLeft));
        Assert.That(said.Select(line => line.GetProperty("id").GetInt32()), Is.EquivalentTo(new[] { 1, 2 }), "each once, in either order: a script does not wait to be greeted");
        Assert.That(said.Single(line => line.GetProperty("id").GetInt32() == 2).GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString(), Is.EqualTo(CLOSED));
    }

    [Test]
    public async Task AnAgentThatReadsNoMoreIsLetGoTest()
    {
        Tool("it");
        await OpenAsync();
        var ending = Bridge().RunAsync(new EndlessInput(), new ClosedOutput(), CancellationToken.None);

        Assert.That(await ending.WaitAsync(SOON), Is.EqualTo(IntelligenceMcpBridgeEnding.AgentLeft));
    }

    [Test]
    public async Task TheHostEndsItTest()
    {
        using var stop = new CancellationTokenSource();
        var agent = new RawAgent(Bridge(), stop.Token);
        await agent.GreetAsync();
        await WaitAsync(() => agent.AnswersTo(1).Count > 0);

        await stop.CancelAsync();

        Assert.That(async () => await agent.Bridge.WaitAsync(SOON), Throws.InstanceOf<OperationCanceledException>());
    }

    #endregion

    #region Door Tests

    [Test]
    public async Task AProgramThatHangsUpAtOnceIsNotThereTest()
    {
        var agent = new RawAgent(Bridge());
        await agent.GreetAsync();
        await WaitAsync(() => agent.AnswersTo(1).Count > 0);
        for (var call = 2; call < 5; call++)
        {
            await using (var door = new NamedPipeServerStream(IntelligenceMcpPipe.NameOf(Program), PipeDirection.InOut, 1, PipeTransmissionMode.Byte, IntelligenceMcpPipe.OPTIONS))
                await door.WaitForConnectionAsync().WaitAsync(SOON);

            await agent.SendAsync(CALL.Replace("ID", $"{call}").Replace("NAME", "it"));
        }

        Tool("it");
        await OpenAsync();
        await WaitAsync(() => agent.Told(NotificationMethods.ToolListChangedNotification) > 0);
        await agent.SendAsync(CALL.Replace("ID", "5").Replace("NAME", "it"));
        await agent.LeaveAsync();

        Assert.That(Enumerable.Range(2, 4).Select(id => Words(agent.AnswersTo(id).Single())), Is.EqualTo(new[] { CLOSED, CLOSED, CLOSED, "it ran" }));
        Assert.That(agent.Told(NotificationMethods.ToolListChangedNotification), Is.EqualTo(1));
    }

    [Test, Platform("Win"), SupportedOSPlatform("windows")]
    public async Task AProgramOfOtherRightsIsSaidToBeOneTest()
    {
        var rules = new PipeSecurity();
        using (var user = WindowsIdentity.GetCurrent())
        {
            rules.AddAccessRule(new PipeAccessRule(user.User!, PipeAccessRights.ReadWrite, AccessControlType.Deny));
            rules.SetOwner(user.User!);
        }

        string refused;
        var agent = new RawAgent(Bridge());
        await agent.GreetAsync();
        await using (NamedPipeServerStreamAcl.Create(IntelligenceMcpPipe.NameOf(Program), PipeDirection.InOut, 1, PipeTransmissionMode.Byte, System.IO.Pipes.PipeOptions.Asynchronous, 0, 0, rules))
        {
            await Task.Delay(500);
            await agent.SendAsync(CALL.Replace("ID", "2").Replace("NAME", "it"));
            await WaitAsync(() => agent.AnswersTo(2).Count > 0);
            refused = Words(agent.AnswersTo(2)[0]);
        }

        Tool("it");
        await OpenAsync();
        await WaitAsync(() => agent.Told(NotificationMethods.ToolListChangedNotification) > 0);
        await agent.SendAsync(CALL.Replace("ID", "3").Replace("NAME", "it"));
        await agent.LeaveAsync();

        Assert.That((refused, Words(agent.AnswersTo(3)[0])), Is.EqualTo((OTHER_RIGHTS, "it ran")), "and it is reached once it is opened as the others are");
    }

    #endregion

    #region Tools

    private IntelligenceMcpBridge Bridge()
    {
        return new IntelligenceMcpBridge(Program)
        {
            Wait = TimeSpan.FromMilliseconds(200), Retry = TimeSpan.FromMilliseconds(50),
            Absence = new IntelligenceMcpAbsence { Server = new IntelligenceMcpServerOptions { Name = "reports", Instructions = "Of the bridge." }, Message = CLOSED, NotAllowedMessage = OTHER_RIGHTS }
        };
    }

    private static async Task<IReadOnlyCollection<bool>> ListenAsync(McpClient client)
    {
        var told = new System.Collections.Concurrent.ConcurrentQueue<bool>();
        client.RegisterNotificationHandler(NotificationMethods.ToolListChangedNotification, (_, _) =>
        {
            told.Enqueue(true);
            return ValueTask.CompletedTask;
        });
        await SubscribeAsync(client);
        return told;
    }

    private static string Words(JsonElement answer)
    {
        return answer.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString()!;
    }

    #endregion
}
