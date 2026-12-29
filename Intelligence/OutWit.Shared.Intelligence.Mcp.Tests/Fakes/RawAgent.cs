using System.IO.Pipelines;
using System.Text;
using System.Text.Json;
using OutWit.Shared.Intelligence.Mcp.Model;

namespace OutWit.Shared.Intelligence.Mcp.Tests.Fakes;

/// <summary>
/// An agent without a client library: it sends lines and keeps every line that comes.
/// </summary>
internal sealed class RawAgent
{
    #region Fields

    private readonly Pipe m_input = new();

    private readonly Pipe m_output = new();

    private readonly List<JsonElement> m_said = [];

    private readonly Task m_reading;

    #endregion

    #region Constructors

    public RawAgent(IntelligenceMcpBridge bridge, CancellationToken cancellationToken = default)
    {
        m_reading = ReadAsync();
        Bridge = Task.Run(async () =>
        {
            try
            {
                return await bridge.RunAsync(m_input.Reader.AsStream(), m_output.Writer.AsStream(), cancellationToken);
            }
            finally
            {
                await m_output.Writer.CompleteAsync();
            }
        }, CancellationToken.None);
    }

    #endregion

    #region Functions

    public async Task SendAsync(params string[] lines)
    {
        foreach (var line in lines)
            await m_input.Writer.WriteAsync(Encoding.UTF8.GetBytes(line + "\n"));
    }

    public Task GreetAsync()
    {
        return SendAsync("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"raw","version":"1"}}}""",
            """{"jsonrpc":"2.0","method":"notifications/initialized"}""");
    }

    /// <summary>No more comes from the agent; it reads to the end.</summary>
    public async Task LeaveAsync()
    {
        await m_input.Writer.CompleteAsync();
        await m_reading;
    }

    public IReadOnlyList<JsonElement> AnswersTo(int id)
    {
        return Said.Where(line => line.TryGetProperty("id", out var member) && member.ValueKind == JsonValueKind.Number && member.GetInt32() == id).ToList();
    }

    public int Told(string method)
    {
        return Said.Count(line => line.TryGetProperty("method", out var member) && member.GetString() == method);
    }

    #endregion

    #region Tools

    private async Task ReadAsync()
    {
        using var reader = new StreamReader(m_output.Reader.AsStream());
        while (await reader.ReadLineAsync() is { } line)
        {
            using var document = JsonDocument.Parse(line);
            lock (m_said)
                m_said.Add(document.RootElement.Clone());
        }
    }

    #endregion

    #region Properties

    public Task<IntelligenceMcpBridgeEnding> Bridge { get; }

    public IReadOnlyList<JsonElement> Said
    {
        get
        {
            lock (m_said)
                return m_said.ToList();
        }
    }

    #endregion
}
