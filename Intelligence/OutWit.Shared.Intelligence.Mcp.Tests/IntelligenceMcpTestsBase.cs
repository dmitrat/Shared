using System.IO.Pipelines;
using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using OutWit.Shared.Intelligence.Mcp.Model;
using OutWit.Shared.Intelligence.Tools;
using OutWit.Shared.Intelligence.Tools.Interfaces;
using OutWit.Shared.Intelligence.Tools.Model;

namespace OutWit.Shared.Intelligence.Mcp.Tests;

/// <summary>
/// An application with a few tools, and agents outside it: the protocol's own client over a pair of streams.
/// </summary>
public abstract class IntelligenceMcpTestsBase
{
    #region Constants

    protected static readonly TimeSpan SOON = TimeSpan.FromSeconds(20);

    #endregion

    #region Fields

    private readonly List<McpClient> m_clients = [];

    private readonly List<Task> m_served = [];

    private CancellationTokenSource m_stop = null!;

    private Pipe m_toServer = null!;

    #endregion

    #region Initialization

    [SetUp]
    public void SetupBase()
    {
        Registry = new IntelligenceToolRegistry();
        Seen = [];
        m_stop = new CancellationTokenSource();
    }

    [TearDown]
    public async Task TearDownBase()
    {
        foreach (var client in m_clients)
            await client.DisposeAsync();

        await m_stop.CancelAsync();
        foreach (var served in m_served)
            await served.ContinueWith(_ => { }, TaskScheduler.Default).WaitAsync(SOON);

        m_clients.Clear();
        m_served.Clear();
        m_stop.Dispose();
    }

    #endregion

    #region Functions

    protected IDisposable Tool(string name, Func<IntelligenceToolInvocation, CancellationToken, Task<IntelligenceToolResult>> run,
        IntelligenceToolEffect effect = IntelligenceToolEffect.Read, string schema = """{"type":"object","additionalProperties":true}""", Action<IntelligenceToolDefinition>? more = null)
    {
        var definition = new IntelligenceToolDefinition { Owner = "tests", Name = name, Description = $"What {name} does.", InputSchema = schema, Effect = effect };
        more?.Invoke(definition);
        return Registry.Register(new IntelligenceToolContribution(definition, new IntelligenceToolHandlerResult(async (call, ct) =>
        {
            lock (Seen)
                Seen.Add(call);

            return await run(call, ct);
        })));
    }

    protected IDisposable Tool(string name, IntelligenceToolEffect effect = IntelligenceToolEffect.Read)
    {
        return Tool(name, (_, _) => Task.FromResult(IntelligenceToolResult.Succeeded($"{name} ran")), effect);
    }

    protected static IntelligenceToolResult Json(string json)
    {
        return IntelligenceToolResult.Succeeded(Element(json));
    }

    protected static JsonElement Element(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    protected IntelligenceMcpServer Server(IntelligenceMcpServerOptions? options = null, IIntelligenceToolPolicy? policy = null)
    {
        return new IntelligenceMcpServer(Registry, new IntelligenceToolDispatcher(Registry, policy), options ?? new IntelligenceMcpServerOptions { Name = "reports" });
    }

    /// <summary>
    /// An agent that speaks with the server; the revision of the protocol is the newest when null.
    /// </summary>
    protected async Task<McpClient> ConnectAsync(IntelligenceMcpServer server, string? revision = null, McpClientOptions? options = null)
    {
        m_toServer = new Pipe();
        var toClient = new Pipe();
        Served = server.RunAsync(new StreamServerTransport(m_toServer.Reader.AsStream(), toClient.Writer.AsStream(), "tests"), m_stop.Token);
        m_served.Add(Served);

        options ??= new McpClientOptions { ClientInfo = new Implementation { Name = "outside-agent", Version = "1.0" } };
        options.ProtocolVersion = revision;
        var client = await McpClient.CreateAsync(new StreamClientTransport(m_toServer.Writer.AsStream(), toClient.Reader.AsStream()), options);
        m_clients.Add(client);
        return client;
    }

    // From the revision without a handshake on, a client is told of nothing it did not ask to be told of.
    protected static async Task SubscribeAsync(McpClient client)
    {
        if (string.CompareOrdinal(client.NegotiatedProtocolVersion, "2026-07-28") < 0)
            return;

        var granted = new TaskCompletionSource();
        await using var acknowledged = client.RegisterNotificationHandler(NotificationMethods.SubscriptionsAcknowledgedNotification, (_, _) =>
        {
            granted.TrySetResult();
            return ValueTask.CompletedTask;
        });
        var asked = new SubscriptionsListenRequestParams { Notifications = new SubscriptionsListenNotifications { ToolsListChanged = true } };
        _ = client.SendRequestAsync(new JsonRpcRequest { Method = RequestMethods.SubscriptionsListen, Params = JsonSerializer.SerializeToNode(asked, McpJsonUtilities.DefaultOptions) })
            .ContinueWith(_ => { }, TaskScheduler.Default);
        await granted.Task.WaitAsync(SOON);
    }

    /// <summary>
    /// The host ends every session.
    /// </summary>
    protected Task StopAsync()
    {
        return m_stop.CancelAsync();
    }

    /// <summary>
    /// The last agent that connected leaves: no more comes from it.
    /// </summary>
    protected ValueTask LeaveAsync()
    {
        return m_toServer.Writer.CompleteAsync();
    }

    protected static async Task WaitAsync(Func<bool> isSo)
    {
        using var late = new CancellationTokenSource(SOON);
        while (!isSo())
            await Task.Delay(20, late.Token);
    }

    protected static string Text(CallToolResult result)
    {
        return string.Concat(result.Content.OfType<TextContentBlock>().Select(block => block.Text));
    }

    #endregion

    #region Properties

    protected IntelligenceToolRegistry Registry { get; private set; } = null!;

    /// <summary>The calls that reached a tool.</summary>
    protected List<IntelligenceToolInvocation> Seen { get; private set; } = null!;

    /// <summary>The session of the last agent that connected.</summary>
    protected Task Served { get; private set; } = Task.CompletedTask;

    #endregion
}
