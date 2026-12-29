using System.IO.Pipelines;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using OutWit.Shared.Intelligence.Mcp.Model;

namespace OutWit.Shared.Intelligence.Mcp.Tests;

/// <summary>
/// Windows of a program, and agents that come to them through a bridge.
/// </summary>
public abstract class IntelligenceMcpPipeTestsBase : IntelligenceMcpTestsBase
{
    #region Constants

    protected static readonly TimeSpan RETRY = TimeSpan.FromMilliseconds(100);

    #endregion

    #region Fields

    private readonly List<(CancellationTokenSource Close, Task Listening)> m_windows = [];

    #endregion

    #region Initialization

    [SetUp]
    public void SetupPipe()
    {
        Program = $"Reports {Guid.NewGuid():N}";
    }

    [TearDown]
    public async Task TearDownPipe()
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

    #region Functions

    protected (IntelligenceMcpListener Listener, CancellationTokenSource Close, Task Listening) Open(IntelligenceMcpServerOptions? options = null)
    {
        var listener = new IntelligenceMcpListener(Server(options), Program) { Retry = RETRY };
        var close = new CancellationTokenSource();
        var listening = Task.Run(() => listener.RunAsync(close.Token));
        m_windows.Add((close, listening));
        return (listener, close, listening);
    }

    protected async Task<(IntelligenceMcpListener Listener, CancellationTokenSource Close, Task Listening)> OpenAsync(IntelligenceMcpServerOptions? options = null)
    {
        var window = Open(options);
        await WaitAsync(() => window.Listener.IsListening);
        return window;
    }

    /// <summary>
    /// An agent that comes through a bridge; the revision of the protocol is the newest when null.
    /// </summary>
    protected async Task<(McpClient Client, Task<IntelligenceMcpBridgeEnding> Bridge, Func<Task> LeaveAsync)> ArriveAsync(IntelligenceMcpBridge? over = null, string? revision = null)
    {
        var (input, output) = (new Pipe(), new Pipe());
        var bridge = Task.Run(async () =>
        {
            var ending = await (over ?? new IntelligenceMcpBridge(Program)).RunAsync(input.Reader.AsStream(), output.Writer.AsStream(), CancellationToken.None);
            await output.Writer.CompleteAsync();
            return ending;
        });
        var client = await McpClient.CreateAsync(new StreamClientTransport(input.Writer.AsStream(), output.Reader.AsStream()),
            new McpClientOptions { ClientInfo = new Implementation { Name = "outside-agent", Version = "1.0" }, ProtocolVersion = revision });
        return (client, bridge, async () => await input.Writer.CompleteAsync());
    }

    #endregion

    #region Properties

    protected string Program { get; private set; } = null!;

    #endregion
}
