using OutWit.Shared.Intelligence.Http;

namespace OutWit.Shared.Intelligence.Provider.OpenAI.Tests
{
    /// <summary>
    /// The lines of an event stream: each end the format allows ends a line, a last line without an end is a line, and
    /// a line over its bound is refused.
    /// </summary>
    [TestFixture]
    public sealed class HttpLinesTests
    {
        #region Line Tests

        [Test]
        public async Task EveryEndTheFormatAllowsEndsALineTest()
        {
            var lines = new HttpLines(new StringReader("one\r\ntwo\rthree\n\nlast"), 100);

            var read = new List<string?>();
            for (var line = await lines.ReadLineAsync(CancellationToken.None); line is not null; line = await lines.ReadLineAsync(CancellationToken.None))
                read.Add(line);

            Assert.That(read, Is.EqualTo(new[] { "one", "two", "three", "", "last" }));
        }

        [Test]
        public void ALineOverItsBoundIsRefusedTest()
        {
            var lines = new HttpLines(new StringReader(new string('x', 101) + "\n"), 100);

            Assert.That(async () => await lines.ReadLineAsync(CancellationToken.None), Throws.TypeOf<InvalidDataException>());
        }

        #endregion
    }
}
