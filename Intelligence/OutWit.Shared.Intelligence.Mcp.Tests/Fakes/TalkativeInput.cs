using System.Text;

namespace OutWit.Shared.Intelligence.Mcp.Tests.Fakes;

/// <summary>
/// An input that always has one line more.
/// </summary>
internal sealed class TalkativeInput : MemoryStream
{
    #region Constants

    private static readonly byte[] LINE = Encoding.UTF8.GetBytes("""{"jsonrpc":"2.0","id":2,"method":"ping"}""" + "\n");

    #endregion

    #region Functions

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        await Task.Yield();
        cancellationToken.ThrowIfCancellationRequested();
        LINE.CopyTo(buffer);
        return LINE.Length;
    }

    #endregion
}
