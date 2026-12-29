using System.Text;

namespace OutWit.Shared.Intelligence.Mcp.Tests.Fakes;

/// <summary>
/// An input that greets and then neither says more nor ends, as a console does whose agent is gone.
/// </summary>
internal sealed class EndlessInput : MemoryStream
{
    #region Constructors

    public EndlessInput()
        : base(Encoding.UTF8.GetBytes("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-11-25","capabilities":{},"clientInfo":{"name":"gone","version":"1"}}}""" + "\n"))
    {
    }

    #endregion

    #region Functions

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        var count = await base.ReadAsync(buffer, cancellationToken);
        if (count == 0)
            await Task.Delay(Timeout.InfiniteTimeSpan, CancellationToken.None);

        return count;
    }

    #endregion
}
