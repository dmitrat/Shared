using System.Text;

namespace OutWit.Shared.Intelligence.Mcp.Tests;

/// <summary>
/// One message to a line, however the stream cuts them.
/// </summary>
[TestFixture]
public class IntelligenceMcpLinesTests
{
    #region Tests

    [TestCase(1)]
    [TestCase(7)]
    [TestCase(1_000_000)]
    public async Task LinesComeWholeTest(int piece)
    {
        var large = new string('x', 200_000);

        var lines = await ReadAsync($"one\n\n  \r\ntwo\r\n{large}\nthe last", piece);

        Assert.That(lines, Is.EqualTo(new[] { "one\n", "two\r\n", large + "\n", "the last\n" }), "blank ones say nothing, and the last one gets its end");
    }

    [TestCase("")]
    [TestCase("\n\n")]
    public async Task WhatSaysNothingIsNoLineTest(string text)
    {
        Assert.That(await ReadAsync(text, 1), Is.Empty);
    }

    [TestCase("no message")]
    [TestCase("[]")]
    [TestCase("{}")]
    [TestCase("""{"jsonrpc":"2.0"}""")]
    public void WhatIsNoMessageIsNoneTest(string line)
    {
        Assert.That(IntelligenceMcpLines.Parse(Encoding.UTF8.GetBytes(line + "\n")), Is.Null);
    }

    #endregion

    #region Tools

    private static async Task<List<string>> ReadAsync(string text, int piece)
    {
        var reader = new IntelligenceMcpLines(new Pieces(Encoding.UTF8.GetBytes(text), piece));
        var lines = new List<string>();
        while (await reader.ReadAsync(CancellationToken.None) is { } line)
            lines.Add(Encoding.UTF8.GetString(line));

        return lines;
    }

    #endregion

    #region Nested

    private sealed class Pieces(byte[] bytes, int piece) : MemoryStream(bytes)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            return base.ReadAsync(buffer[..Math.Min(piece, buffer.Length)], cancellationToken);
        }
    }

    #endregion
}
