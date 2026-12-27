using ModelContextProtocol;
using OutWit.Shared.Intelligence.Tools.Model;

namespace OutWit.Shared.Intelligence.Mcp.Tests;

/// <summary>
/// A call's steps as the protocol's notifications: in order, one after another, each number above the last, the same
/// words once, a stream of shares paced; a client that has gone changes nothing for the call.
/// </summary>
[TestFixture]
public class IntelligenceMcpProgressTests
{
    private List<ProgressNotificationValue> m_sent = null!;
    private StoppedClock m_clock = null!;

    [SetUp]
    public void Setup()
    {
        m_sent = [];
        m_clock = new StoppedClock();
    }

    #region Functions

    private Task Send(ProgressNotificationValue value)
    {
        m_sent.Add(value);
        return Task.CompletedTask;
    }

    private IEnumerable<string?> Told() => m_sent.Select(value => value.Message);

    #endregion

    #region Order Tests

    [Test]
    public async Task EveryStepIsSentInTheOrderSaidAndAllBeforeTheDrainEndsTest()
    {
        var progress = new IntelligenceMcpProgress(async value =>
        {
            // The first is the slowest: sent side by side they would arrive the other way round.
            await Task.Delay(value.Message == "step 1" ? 60 : 1);
            lock (m_sent)
                m_sent.Add(value);
        }, m_clock);

        for (var step = 1; step <= 10; step++)
            progress.Report(new IntelligenceToolStep($"step {step}", step / 10.0));

        await progress.DrainAsync();

        Assert.That(Told(), Is.EqualTo(Enumerable.Range(1, 10).Select(step => $"step {step}")));
        Assert.That(m_sent[^1].Progress, Is.EqualTo(100f));
        Assert.That(m_sent.Select(value => value.Total), Is.All.EqualTo((float)IntelligenceMcpProgress.TOTAL));
    }

    [Test]
    public async Task TheNumberRisesWhereTheShareDoesNotTest()
    {
        var progress = new IntelligenceMcpProgress(Send, m_clock);

        progress.Report(new IntelligenceToolStep("reading"));
        progress.Report(new IntelligenceToolStep("uploading"));
        progress.Report(new IntelligenceToolStep("running", 0.5));
        progress.Report(new IntelligenceToolStep("running: back to the queue", 0.2));
        progress.Report(new IntelligenceToolStep("completed", 1));
        await progress.DrainAsync();

        var numbers = m_sent.Select(value => value.Progress).ToArray();
        Assert.That(numbers, Is.Ordered.Ascending.And.Unique);
        Assert.That(numbers[2], Is.EqualTo(50f));
        Assert.That(numbers[3], Is.EqualTo(50f).Within(0.01), "a share that fell back is no step back for the client");
    }

    #endregion

    #region Pace Tests

    [Test]
    public async Task TheSameWordsAreSaidOnceTest()
    {
        var progress = new IntelligenceMcpProgress(Send, m_clock);

        progress.Report(new IntelligenceToolStep("queued"));
        m_clock.Pass(IntelligenceMcpProgress.PACE * 4);
        progress.Report(new IntelligenceToolStep("queued"));
        progress.Report(new IntelligenceToolStep("running"));
        await progress.DrainAsync();

        Assert.That(Told(), Is.EqualTo(new[] { "queued", "running" }));
    }

    [Test]
    public async Task AStreamOfSharesIsPacedAndItsWordsAreNotTest()
    {
        var progress = new IntelligenceMcpProgress(Send, m_clock);

        progress.Report(new IntelligenceToolStep("uploading", 0.1));
        progress.Report(new IntelligenceToolStep("uploading", 0.2));
        m_clock.Pass(IntelligenceMcpProgress.PACE);
        progress.Report(new IntelligenceToolStep("uploading", 0.3));
        progress.Report(new IntelligenceToolStep("uploading", 0.4));
        progress.Report(new IntelligenceToolStep("submitted", 0.4));
        await progress.DrainAsync();

        Assert.That(m_sent.Select(value => (value.Message, (int)Math.Round(value.Progress))), Is.EqualTo(new[] { ("uploading", 10), ("uploading", 30), ("submitted", 40) }));
    }

    #endregion

    #region Failure Tests

    [Test]
    public async Task AClientThatHasGoneChangesNothingForTheCallTest()
    {
        var progress = new IntelligenceMcpProgress(_ => throw new IOException("the pipe is closed"), m_clock);

        progress.Report(new IntelligenceToolStep("one"));
        progress.Report(new IntelligenceToolStep("two"));

        await progress.DrainAsync();
    }

    #endregion

    #region Nested

    private sealed class StoppedClock : TimeProvider
    {
        private long m_now;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => m_now;

        public void Pass(TimeSpan time) => m_now += time.Ticks;
    }

    #endregion
}
