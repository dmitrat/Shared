namespace OutWit.Shared.Intelligence.Mcp.Tests.Fakes;

/// <summary>
/// An output nobody reads any more.
/// </summary>
internal sealed class ClosedOutput : MemoryStream
{
    #region Functions

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        throw new IOException("the pipe is being closed");
    }

    #endregion
}
