using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using OutWit.Shared.Intelligence.Mcp.Model;
using OutWit.Shared.Intelligence.Mcp.Tests.Fakes;
using OutWit.Shared.Intelligence.Tools;
using OutWit.Shared.Intelligence.Tools.Exceptions;
using OutWit.Shared.Intelligence.Tools.Model;

namespace OutWit.Shared.Intelligence.Mcp.Tests;

/// <summary>
/// The application's tools as an agent outside meets them, under the protocol's revision with a handshake and under the one
/// without: listed with their schemas and hints, called through the host's dispatcher, answered part by part.
/// </summary>
[TestFixture("2025-11-25")]
[TestFixture("2026-07-28")]
public class IntelligenceMcpServerTests(string revision) : IntelligenceMcpTestsBase
{
    #region Listing Tests

    [Test]
    public async Task TheServerSaysWhoItIsTest()
    {
        var client = await ConnectAsync(Server(new IntelligenceMcpServerOptions { Name = "reports", Title = "Reports", Version = "4.2", Instructions = "Open a report first." }), revision);

        Assert.That(client.NegotiatedProtocolVersion, Is.EqualTo(revision));
        Assert.That(client.ServerInfo?.Name, Is.EqualTo("reports"));
        Assert.That(client.ServerInfo?.Title, Is.EqualTo("Reports"));
        Assert.That(client.ServerInfo?.Version, Is.EqualTo("4.2"));
        Assert.That(client.ServerInstructions, Is.EqualTo("Open a report first."));
        Assert.That(client.ServerCapabilities.Tools?.ListChanged, Is.True);
    }

    [Test]
    public async Task EveryToolIsListedWithItsSchemaInTheOrderRegisteredTest()
    {
        Tool("page_open", (_, _) => Task.FromResult(IntelligenceToolResult.Succeeded("open")), IntelligenceToolEffect.Navigate,
            """{"type":"object","properties":{"page":{"type":"string"}},"required":["page"]}""", definition => definition.Title = "Open a page");
        Tool("a_rare_one", (_, _) => Task.FromResult(IntelligenceToolResult.Succeeded("rare")), more: definition => definition.IsDeferred = true);
        var client = await ConnectAsync(Server(), revision);

        var tools = await client.ListToolsAsync();

        Assert.That(tools.Select(tool => tool.Name), Is.EqualTo(new[] { "page_open", "a_rare_one" }), "an agent outside looks among them itself: a deferred tool is listed as well");
        Assert.That(tools[0].ProtocolTool.Title, Is.EqualTo("Open a page"));
        Assert.That(tools[0].Description, Is.EqualTo("What page_open does."));
        Assert.That(tools[0].ProtocolTool.InputSchema.GetProperty("required")[0].GetString(), Is.EqualTo("page"));
        Assert.That(tools[1].ProtocolTool.Title, Is.Null);
    }

    [TestCase(IntelligenceToolEffect.Read, true, null)]
    [TestCase(IntelligenceToolEffect.Navigate, false, false)]
    [TestCase(IntelligenceToolEffect.Visualize, false, false)]
    [TestCase(IntelligenceToolEffect.Compute, false, false)]
    [TestCase(IntelligenceToolEffect.Create, false, false)]
    [TestCase(IntelligenceToolEffect.Modify, false, true)]
    [TestCase(IntelligenceToolEffect.Delete, false, true)]
    [TestCase(IntelligenceToolEffect.Publish, false, true)]
    public async Task AToolSaysWhatItDoesToWhatIsThereTest(IntelligenceToolEffect effect, bool isRead, bool? isDestructive)
    {
        Tool("it", effect);
        var client = await ConnectAsync(Server(), revision);

        var hints = (await client.ListToolsAsync())[0].ProtocolTool.Annotations!;

        Assert.That(hints.ReadOnlyHint, Is.EqualTo(isRead));
        Assert.That(hints.DestructiveHint, Is.EqualTo(isDestructive));
        Assert.That(hints.OpenWorldHint, Is.EqualTo(effect == IntelligenceToolEffect.Publish), "unsaid is yes to a client");
    }

    [Test]
    public async Task OnlyAToolThatSaysSoMayBeCalledAgainTest()
    {
        Tool("again", (_, _) => Task.FromResult(Json("{}")), IntelligenceToolEffect.Modify, more: definition => definition.Replay = IntelligenceToolReplay.Idempotent);
        Tool("unsaid", IntelligenceToolEffect.Modify);
        var client = await ConnectAsync(Server(), revision);

        var tools = await client.ListToolsAsync();

        Assert.That(tools.Select(tool => tool.ProtocolTool.Annotations!.IdempotentHint), Is.EqualTo(new bool?[] { true, false }));
    }

    [Test]
    public async Task ASchemaThatDoesNotSayItIsAnObjectIsListedAsOneTest()
    {
        Tool("loose", (_, _) => Task.FromResult(Json("{}")), schema: """{"properties":{"page":{"type":"string"}}}""");
        var client = await ConnectAsync(Server(), revision);

        var schema = (await client.ListToolsAsync())[0].ProtocolTool.InputSchema;

        Assert.That(schema.GetProperty("type").GetString(), Is.EqualTo("object"));
        Assert.That(schema.GetProperty("properties").GetProperty("page").GetProperty("type").GetString(), Is.EqualTo("string"));
    }

    [Test]
    public async Task ADeclaredAnswerIsListedWhenItIsAnObjectTest()
    {
        Tool("sum", (_, _) => Task.FromResult(Json("""{"sum":3}""")), more: definition => definition.OutputSchema = """{"type":"object","properties":{"sum":{"type":"integer"}}}""");
        Tool("rows", (_, _) => Task.FromResult(Json("[1,2]")), more: definition => definition.OutputSchema = """{"type":"array","items":{"type":"integer"}}""");
        var client = await ConnectAsync(Server(), revision);

        var tools = await client.ListToolsAsync();
        var sum = await client.CallToolAsync("sum");
        var rows = await client.CallToolAsync("rows");

        Assert.That(tools[0].ProtocolTool.OutputSchema?.GetProperty("properties").TryGetProperty("sum", out _), Is.True);
        Assert.That(tools[1].ProtocolTool.OutputSchema, Is.Null, "clients of earlier revisions refuse the whole list for it");
        Assert.That(sum.StructuredContent?.GetProperty("sum").GetInt32(), Is.EqualTo(3));
        Assert.That(rows.StructuredContent, Is.Null);
        Assert.That(Text(rows), Is.EqualTo("[1,2]"));
    }

    [Test]
    public async Task WhatTheHostKeepsToItselfIsNotThereForAnAgentOutsideTest()
    {
        Tool("open_page");
        Tool("inner");
        var client = await ConnectAsync(Server(new IntelligenceMcpServerOptions { Name = "reports", Offers = tool => tool.Name != "inner" }), revision);

        var tools = await client.ListToolsAsync();

        Assert.That(tools.Select(tool => tool.Name), Is.EqualTo(new[] { "open_page" }));
        Assert.ThrowsAsync<McpProtocolException>(async () => await client.CallToolAsync("inner"));
        Assert.That(Seen, Is.Empty);
    }

    #endregion

    #region Answer Tests

    [Test]
    public async Task AnAnswersPartsComeInOrderTest()
    {
        var png = new byte[] { 1, 2, 3, 250 };
        Tool("chart", (_, _) => Task.FromResult(IntelligenceToolResult.Succeeded(
        [
            new IntelligenceToolJsonPart(Element("""{"points":2}""")), new IntelligenceToolImagePart(png, "image/png", "Sales by month"), new IntelligenceToolTextPart("In thousands.")
        ])));
        var client = await ConnectAsync(Server(), revision);

        var answer = await client.CallToolAsync("chart");

        Assert.That(answer.IsError, Is.Not.True);
        Assert.That(answer.Content.Select(block => block.Type), Is.EqualTo(new[] { "text", "text", "image", "text" }));
        Assert.That(Text(answer), Is.EqualTo("""{"points":2}Sales by monthIn thousands."""));
        var image = answer.Content.OfType<ImageContentBlock>().Single();
        Assert.That(image.MimeType, Is.EqualTo("image/png"));
        Assert.That(image.DecodedData.ToArray(), Is.EqualTo(png));
        Assert.That(answer.StructuredContent, Is.Null, "a client that prefers it would show its model nothing else");
    }

    [Test]
    public async Task ADeclaredAnswerStaysStructuredBesideAnImageTest()
    {
        Tool("chart", (_, _) => Task.FromResult(IntelligenceToolResult.Succeeded([new IntelligenceToolJsonPart(Element("""{"points":2}""")), new IntelligenceToolImagePart(new byte[] { 1 }, "image/png", "Sales")])),
            more: definition => definition.OutputSchema = """{"type":"object","properties":{"points":{"type":"integer"}}}""");
        var client = await ConnectAsync(Server(), revision);
        await client.ListToolsAsync();

        var answer = await client.CallToolAsync("chart");

        Assert.That(answer.StructuredContent?.GetProperty("points").GetInt32(), Is.EqualTo(2), "clients refuse an answer without what was declared");
        Assert.That(answer.Content.OfType<ImageContentBlock>().Count(), Is.EqualTo(1));
    }

    [Test]
    public async Task ACallThatDidNotSucceedIsAnErrorInWordsAndTheSessionGoesOnTest()
    {
        Tool("refuses", (_, _) => throw new IntelligenceToolRefusedException("there is no report open"));
        Tool("fails", (_, _) => throw new InvalidOperationException("a secret of the host"));
        Tool("strict", (_, _) => Task.FromResult(Json("{}")), schema: """{"type":"object","properties":{"page":{"type":"integer"}},"required":["page"]}""");
        var client = await ConnectAsync(Server(), revision);

        var refused = await client.CallToolAsync("refuses");
        var failed = await client.CallToolAsync("fails");
        var wrong = await client.CallToolAsync("strict", new Dictionary<string, object?> { ["page"] = "one" });
        var right = await client.CallToolAsync("strict", new Dictionary<string, object?> { ["page"] = 1 });

        Assert.That((refused.IsError, Text(refused)), Is.EqualTo(((bool?)true, "there is no report open")));
        Assert.That((failed.IsError, Text(failed)), Is.EqualTo(((bool?)true, "the tool 'fails' failed")));
        Assert.That(wrong.IsError, Is.True);
        Assert.That(Text(wrong), Does.Contain("page"));
        Assert.That(right.IsError, Is.Not.True);
    }

    [Test]
    public async Task AToolThatIsNotThereIsAnErrorOfTheProtocolTest()
    {
        var retired = Tool("gone");
        var client = await ConnectAsync(Server(), revision);
        retired.Dispose();

        var error = Assert.ThrowsAsync<McpProtocolException>(async () => await client.CallToolAsync("gone"));

        Assert.That(error!.ErrorCode, Is.EqualTo(McpErrorCode.InvalidParams));
        Assert.That(error.Message, Does.Contain("'gone'"));
    }

    #endregion

    #region Call Tests

    [Test]
    public async Task ThePolicyAndTheToolAreToldWhoCallsTest()
    {
        Tool("it");
        var server = Server(new IntelligenceMcpServerOptions { Name = "reports", Origin = "outside", Principal = "the user" });
        var one = await ConnectAsync(server, revision);
        var other = await ConnectAsync(server, revision, new McpClientOptions { ClientInfo = new Implementation { Name = " an\nother\u001b[31m " + new string('x', 500), Version = "2" } });

        await one.CallToolAsync("it", new Dictionary<string, object?> { ["page"] = 7 });
        await one.CallToolAsync("it");
        await other.CallToolAsync("it");

        Assert.That(Seen.Select(call => call.Origin), Is.All.EqualTo("outside"));
        Assert.That(Seen.Select(call => call.Principal), Is.All.EqualTo("the user"));
        Assert.That(Seen.Select(call => call.CallId), Is.All.Not.Empty);
        Assert.That(Seen[0].Arguments.GetRawText(), Is.EqualTo("""{"page":7}"""));
        Assert.That(Seen[0].CallId, Is.Not.EqualTo(Seen[1].CallId));
        Assert.That(Seen[0].SessionId, Is.EqualTo(Seen[1].SessionId).And.Not.Empty);
        Assert.That(Seen[2].SessionId, Is.Not.EqualTo(Seen[0].SessionId));
        Assert.That(Seen[0].Caller, Is.EqualTo("outside-agent"));
        Assert.That(Seen[2].Caller, Does.StartWith("another[31m x").And.Length.LessThanOrEqualTo(100), "a client may call itself anything: no line breaks, no codes, no end");
    }

    [Test]
    public async Task EveryStepIsToldWhileTheCallRunsTest()
    {
        var told = new List<ProgressNotificationValue>();
        Tool("long", async (call, _) =>
        {
            for (var step = 1; step <= 5; step++)
            {
                call.Progress!.Report(new IntelligenceToolStep($"step {step}", step / 5.0));
                var count = step;
                await WaitAsync(() => { lock (told) return told.Count == count; });
            }

            return IntelligenceToolResult.Succeeded("done");
        });
        var client = await ConnectAsync(Server(), revision);

        var answer = await client.CallToolAsync("long", progress: new Steps(told));

        Assert.That(Text(answer), Is.EqualTo("done"));

        Assert.That(told.Select(step => step.Message), Is.EqualTo(Enumerable.Range(1, 5).Select(step => $"step {step}")));
        Assert.That(told[^1].Progress, Is.EqualTo(100f));
    }

    [Test]
    public async Task ACallItsAgentCancelsIsCancelledTest()
    {
        var (begun, cancelled) = (new TaskCompletionSource(), new TaskCompletionSource());
        Tool("endless", async (_, ct) =>
        {
            using var registration = ct.Register(() => cancelled.TrySetResult());
            begun.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return IntelligenceToolResult.Succeeded("never");
        });
        Tool("it");
        var client = await ConnectAsync(Server(), revision);
        using var cancel = new CancellationTokenSource();

        var call = client.CallToolAsync("endless", cancellationToken: cancel.Token).AsTask();
        await begun.Task.WaitAsync(SOON);
        await cancel.CancelAsync();

        Assert.That(async () => await call, Throws.InstanceOf<OperationCanceledException>());
        await cancelled.Task.WaitAsync(SOON);
        Assert.That(Text(await client.CallToolAsync("it")), Is.EqualTo("it ran"));
    }

    [Test]
    public async Task ACallItsAgentLeftBehindHasAMomentToEndTest()
    {
        var (begun, cancelled) = (new TaskCompletionSource(), new TaskCompletionSource());
        Tool("endless", async (_, ct) =>
        {
            using var registration = ct.Register(() => cancelled.TrySetResult());
            begun.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return IntelligenceToolResult.Succeeded("never");
        });
        var client = await ConnectAsync(Server(new IntelligenceMcpServerOptions { Name = "reports", Grace = TimeSpan.FromMilliseconds(600) }), revision);

        _ = client.CallToolAsync("endless").AsTask().ContinueWith(_ => { }, TaskScheduler.Default);
        await begun.Task.WaitAsync(SOON);
        await LeaveAsync();
        await Task.Delay(150);
        var isLetGoOn = !cancelled.Task.IsCompleted;
        await cancelled.Task.WaitAsync(SOON);
        await Served.WaitAsync(SOON);

        Assert.That(isLetGoOn, Is.True);
    }

    [Test]
    public async Task AHostThatStopsCancelsWhatRunsTest()
    {
        var (begun, cancelled) = (new TaskCompletionSource(), new TaskCompletionSource());
        Tool("endless", async (_, ct) =>
        {
            await using var registration = ct.Register(() => cancelled.TrySetResult());
            begun.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return IntelligenceToolResult.Succeeded("never");
        });
        var client = await ConnectAsync(Server(), revision);
        _ = client.CallToolAsync("endless").AsTask().ContinueWith(_ => { }, TaskScheduler.Default);
        await begun.Task.WaitAsync(SOON);

        await StopAsync();

        await cancelled.Task.WaitAsync(SOON);
        await Served.WaitAsync(SOON);
    }

    #endregion

    #region Change Tests

    [Test]
    public async Task AChangedListIsToldOnceForARunOfChangesTest()
    {
        Tool("it");
        var told = 0;
        var client = await ConnectAsync(Server(), revision, Listening(() => Interlocked.Increment(ref told)));
        await client.ListToolsAsync();
        await SubscribeAsync(client);

        for (var tool = 0; tool < 10; tool++)
            Tool($"more_{tool}");

        await WaitAsync(() => Volatile.Read(ref told) > 0);
        await Task.Delay(IntelligenceMcpChanges.SETTLE * 3);

        Assert.That(told, Is.EqualTo(1));
        Assert.That(await client.ListToolsAsync(), Has.Count.EqualTo(11));
    }

    [Test]
    public async Task AToolRetiredIsAChangeToTest()
    {
        var retired = Tool("it");
        var told = 0;
        var client = await ConnectAsync(Server(), revision, Listening(() => Interlocked.Increment(ref told)));
        await client.ListToolsAsync();
        await SubscribeAsync(client);

        retired.Dispose();

        await WaitAsync(() => Volatile.Read(ref told) == 1);
        Assert.That(await client.ListToolsAsync(), Is.Empty);
    }

    [Test]
    public async Task AnAgentThatReadTheChangedListIsNotToldTest()
    {
        var told = 0;
        var client = await ConnectAsync(Server(), revision, Listening(() => Interlocked.Increment(ref told)));
        await SubscribeAsync(client);

        Tool("it");
        await client.ListToolsAsync();
        await Task.Delay(IntelligenceMcpChanges.SETTLE * 4);

        Assert.That(told, Is.Zero);
    }

    [Test]
    public async Task ASessionThatIsOverListensToTheRegistryNoMoreTest()
    {
        var registry = new CountedRegistry();
        var server = new IntelligenceMcpServer(registry, new IntelligenceToolDispatcher(registry), new IntelligenceMcpServerOptions { Name = "reports" });
        var client = await ConnectAsync(server, revision);
        await client.ListToolsAsync();
        var during = registry.Listeners;

        await LeaveAsync();
        await Served.WaitAsync(SOON);

        Assert.That((during, registry.Listeners), Is.EqualTo((1, 0)));
    }

    #endregion

    #region Tools

    private static McpClientOptions Listening(Action told)
    {
        return new McpClientOptions
        {
            ClientInfo = new Implementation { Name = "outside-agent", Version = "1.0" },
            Handlers = new McpClientHandlers
            {
                NotificationHandlers =
                [
                    new(NotificationMethods.ToolListChangedNotification, (_, _) =>
                    {
                        told();
                        return ValueTask.CompletedTask;
                    })
                ]
            }
        };
    }

    #endregion

    #region Nested

    private sealed class Steps(List<ProgressNotificationValue> told) : IProgress<ProgressNotificationValue>
    {
        public void Report(ProgressNotificationValue value)
        {
            lock (told)
                told.Add(value);
        }
    }

    #endregion
}
