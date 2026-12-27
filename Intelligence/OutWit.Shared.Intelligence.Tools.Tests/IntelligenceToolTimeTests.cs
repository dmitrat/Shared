using System.Text.Json;
using OutWit.Shared.Intelligence.Tools.Interfaces;
using OutWit.Shared.Intelligence.Tools.Model;

namespace OutWit.Shared.Intelligence.Tools.Tests;

/// <summary>
/// The time of a call: a tool with a limit is stopped at it and says so, one without runs as long as its caller lets it,
/// and the time a person is asked counts against no limit and is told to whoever else measures the call.
/// </summary>
[TestFixture]
public class IntelligenceToolTimeTests
{
    #region Constants

    private static readonly TimeSpan SHORT = TimeSpan.FromMilliseconds(200);

    private static readonly TimeSpan LONGER = TimeSpan.FromMilliseconds(600);

    #endregion

    #region Limit Tests

    [TestCase(IntelligenceToolEffect.Read, IntelligenceToolStatus.Failed)]
    [TestCase(IntelligenceToolEffect.Modify, IntelligenceToolStatus.OutcomeUnknown)]
    public async Task ACallLongerThanItsToolAllowsIsStoppedTest(IntelligenceToolEffect effect, IntelligenceToolStatus status)
    {
        var result = await RunAsync(SHORT, effect, async (_, ct) => await Task.Delay(Timeout.InfiniteTimeSpan, ct));

        Assert.Multiple(() =>
        {
            Assert.That((result.Status, result.Code), Is.EqualTo((status, IntelligenceToolDispatcher.TIME_SPENT)));
            Assert.That(result.Message, Does.Contain("'analyse' took longer than its 0.2 seconds"));
        });
    }

    [Test]
    public async Task ACallWithinItsLimitAnswersTest()
    {
        var result = await RunAsync(TimeSpan.FromSeconds(30), IntelligenceToolEffect.Read, async (_, ct) => await Task.Delay(SHORT, ct));

        Assert.That(result.IsSucceeded, Is.True, result.Message);
    }

    [Test]
    public void ACallCancelledByItsCallerIsCancelledTest()
    {
        using var source = new CancellationTokenSource(SHORT);

        Assert.That(async () => await RunAsync(TimeSpan.FromSeconds(30), IntelligenceToolEffect.Read, async (_, ct) => await Task.Delay(Timeout.InfiniteTimeSpan, ct), token: source.Token),
            Throws.InstanceOf<OperationCanceledException>());
    }

    [TestCase(0)]
    [TestCase(-5)]
    [TestCase(48 * 60)]
    public void ALimitThatIsNoneIsRefusedTest(int minutes)
    {
        var definition = new IntelligenceToolDefinition { Owner = "test", Name = "analyse", Description = "Analyses.", MaximumTime = TimeSpan.FromMinutes(minutes) };

        Assert.That(definition.Problem(), Does.Contain("time"));
    }

    #endregion

    #region Person Tests

    [Test]
    public async Task APersonsTimeIsNotTheToolsTest()
    {
        var result = await RunAsync(SHORT * 2, IntelligenceToolEffect.Read, async (call, ct) =>
        {
            using (call.PersonIsAsked())
                await Task.Delay(LONGER, ct);
        });

        Assert.That(result.IsSucceeded, Is.True, result.Message);
    }

    [Test]
    public async Task AfterTheAnswerTheToolsTimeGoesOnTest()
    {
        var result = await RunAsync(SHORT, IntelligenceToolEffect.Read, async (call, ct) =>
        {
            using (call.PersonIsAsked())
                await Task.Delay(SHORT, ct);

            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
        });

        Assert.That(result.Code, Is.EqualTo(IntelligenceToolDispatcher.TIME_SPENT));
    }

    [Test]
    public async Task WhoeverMeasuresTheCallIsToldOnceTest()
    {
        var measured = new Measured();

        await RunAsync(null, IntelligenceToolEffect.Read, (call, _) =>
        {
            var first = call.PersonIsAsked();
            using (call.PersonIsAsked())
                first.Dispose();

            first.Dispose();
            Assert.That((measured.Asked, measured.Answered), Is.EqualTo((1, 1)), "two questions at once are one time, and an answer counts once");
            using (call.PersonIsAsked())
                return Task.CompletedTask;
        }, measured);

        Assert.That((measured.Asked, measured.Answered), Is.EqualTo((2, 2)));
    }

    [Test]
    public async Task AQuestionLeftOpenEndsWithTheCallTest()
    {
        var measured = new Measured();
        IntelligenceToolInvocation? kept = null;

        await RunAsync(null, IntelligenceToolEffect.Read, (call, _) =>
        {
            kept = call;
            call.PersonIsAsked();
            return Task.CompletedTask;
        }, measured);
        kept!.PersonIsAsked().Dispose();

        Assert.That((measured.Asked, measured.Answered), Is.EqualTo((1, 1)), "closed with the call, and a call that ended stops no clock");
    }

    [Test]
    public void ACallNobodyMeasuresMayAskTest()
    {
        var call = new IntelligenceToolInvocation("analyse", default);

        Assert.That(() => call.PersonIsAsked().Dispose(), Throws.Nothing);
    }

    #endregion

    #region Tools

    private static async Task<IntelligenceToolResult> RunAsync(TimeSpan? limit, IntelligenceToolEffect effect, Func<IntelligenceToolInvocation, CancellationToken, Task> work,
        IIntelligencePersonTime? time = null, CancellationToken token = default)
    {
        var registry = new IntelligenceToolRegistry();
        registry.Register(new IntelligenceToolContribution(
            new IntelligenceToolDefinition { Owner = "test", Name = "analyse", Description = "Analyses.", Effect = effect, MaximumTime = limit },
            IntelligenceToolHandlerJson.OfCall(async (call, ct) =>
            {
                await work(call, ct);
                return JsonSerializer.SerializeToElement(new { done = true });
            })));
        return await new IntelligenceToolDispatcher(registry).InvokeAsync(new IntelligenceToolInvocation("analyse", default) { PersonTime = time }, token);
    }

    #endregion

    #region Nested

    private sealed class Measured : IIntelligencePersonTime, IDisposable
    {
        public int Asked { get; private set; }

        public int Answered { get; private set; }

        public IDisposable PersonIsAsked()
        {
            Asked++;
            return this;
        }

        public void Dispose()
        {
            Answered++;
        }
    }

    #endregion
}
