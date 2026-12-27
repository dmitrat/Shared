using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using OutWit.Shared.Intelligence.Agent.Interfaces;
using OutWit.Shared.Intelligence.Agent.Model;
using OutWit.Shared.Intelligence.Mcp.Model;
using OutWit.Shared.Intelligence.Mcp.Tests.Fakes;
using OutWit.Shared.Intelligence.Tools;
using OutWit.Shared.Intelligence.Tools.Model;

namespace OutWit.Shared.Intelligence.Mcp.Tests;

/// <summary>
/// A call from outside that the policy wants approved: the application's own window asks, says who wants what, and only a
/// yes to this very call runs it.
/// </summary>
[TestFixture]
public class IntelligenceMcpApprovalTests : IntelligenceMcpTestsBase
{
    #region Tests

    [Test]
    public async Task ThePersonIsAskedInTheWindowAndTheCallRunsWithTheirApprovalTest()
    {
        var window = new WindowBroker((request, _) => Task.FromResult<IntelligenceToolApproval?>(WindowBroker.Approval(request)));

        var answer = await CallAsync(window, new AskingPolicy());

        Assert.That((answer.IsError ?? false, Text(answer)), Is.EqualTo((false, "page_remove ran")));
        var shown = window.Shown.Single();
        Assert.That(shown.ToolName, Is.EqualTo("page_remove"));
        Assert.That(shown.Arguments, Is.EqualTo("""{"page":3}"""));
        Assert.That(shown.Reason, Is.EqualTo("it removes the page"));
        Assert.That(shown.Origin, Is.EqualTo("mcp"));
        Assert.That(shown.Caller, Is.EqualTo("outside-agent"));
        Assert.That(Seen.Single().Approval?.ApprovedBy, Is.EqualTo("the person"));
        Assert.That(Seen.Single().SessionId, Is.EqualTo(shown.SessionId).And.Not.Empty);
        Assert.That((Seen.Single().CallId, Seen.Single().Caller, Seen.Single().Origin), Is.EqualTo((shown.CallId, "outside-agent", "mcp")));
    }

    [Test]
    public async Task ACallTheyDeclineDoesNotRunTest()
    {
        await RefusedAsync(new WindowBroker((_, _) => Task.FromResult<IntelligenceToolApproval?>(null)), "did not approve");
    }

    [Test]
    public async Task AnApprovalOfAnotherCallIsNoneTest()
    {
        await RefusedAsync(new WindowBroker((_, _) => Task.FromResult<IntelligenceToolApproval?>(new IntelligenceToolApproval { ProposalId = "another" })), "did not approve");
    }

    [Test]
    public async Task WithNobodyToAskItDoesNotRunTest()
    {
        await RefusedAsync(null, "nobody can be asked here (it removes the page)");
    }

    [Test]
    public async Task AWindowThatFailsApprovesNothingTest()
    {
        await RefusedAsync(new WindowBroker((_, _) => throw new InvalidOperationException("a secret of the window")), "could not be asked for");
    }

    [Test]
    public async Task ThePolicyStillDecidesOverAnApprovalTest()
    {
        var policy = new AskingPolicy { IsStrict = true };

        var answer = await CallAsync(new WindowBroker((request, _) => Task.FromResult<IntelligenceToolApproval?>(WindowBroker.Approval(request))), policy);

        Assert.That((answer.IsError, Text(answer)), Is.EqualTo(((bool?)true, "not even with an approval")));
        Assert.That(policy.Decided, Has.Count.EqualTo(2));
        Assert.That(Seen, Is.Empty);
    }

    [Test]
    public async Task AnAgentThatGivesUpTakesTheQuestionAwayTest()
    {
        var (shown, taken) = (new TaskCompletionSource(), new TaskCompletionSource());
        var window = new WindowBroker(async (_, ct) =>
        {
            shown.TrySetResult();
            await using var registration = ct.Register(() => taken.TrySetResult());
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return null;
        });
        using var cancel = new CancellationTokenSource();

        var call = CallAsync(window, new AskingPolicy(), cancel.Token);
        await shown.Task.WaitAsync(SOON);
        await cancel.CancelAsync();

        Assert.That(async () => await call, Throws.InstanceOf<OperationCanceledException>());
        await taken.Task.WaitAsync(SOON);
        Assert.That(Seen, Is.Empty);
    }

    [Test]
    public async Task AnAgentIsToldThatAPersonStillDecidesTest()
    {
        var decided = new TaskCompletionSource<IntelligenceToolApproval?>();
        IntelligenceApprovalRequest? asked = null;
        var window = new WindowBroker((request, _) =>
        {
            asked = request;
            return decided.Task;
        });
        Tool("page_remove", IntelligenceToolEffect.Delete);
        var calls = new IntelligenceMcpCalls(new IntelligenceToolDispatcher(Registry, new AskingPolicy()), new IntelligenceMcpServerOptions { Name = "reports", Title = "Reports", Approvals = window },
            NullLogger.Instance) { Pulse = TimeSpan.FromMilliseconds(30) };
        var told = new List<ProgressNotificationValue>();
        var progress = new IntelligenceMcpProgress(step =>
        {
            lock (told)
                told.Add(step);

            return Task.CompletedTask;
        });

        var call = calls.RunAsync(new IntelligenceToolInvocation("page_remove", Element("{}")), progress, CancellationToken.None);
        await WaitAsync(() => { lock (told) return told.Count >= 4; });
        decided.SetResult(WindowBroker.Approval(asked!));
        var result = await call.WaitAsync(SOON);
        await progress.DrainAsync();

        Assert.That(result.IsSucceeded, Is.True);
        Assert.That(told.Select(step => step.Message), Is.All.EqualTo("waiting for a person's approval in Reports"));
        Assert.That(told.Select(step => step.Progress), Is.Ordered.And.Unique);
    }

    #endregion

    #region Tools

    private async Task<CallToolResult> CallAsync(IIntelligenceApprovalBroker? window, AskingPolicy policy, CancellationToken cancellationToken = default)
    {
        Tool("page_remove", IntelligenceToolEffect.Delete);
        var client = await ConnectAsync(Server(new IntelligenceMcpServerOptions { Name = "reports", Approvals = window }, policy));
        return await client.CallToolAsync("page_remove", new Dictionary<string, object?> { ["page"] = 3 }, cancellationToken: cancellationToken);
    }

    private async Task RefusedAsync(WindowBroker? window, string words)
    {
        var answer = await CallAsync(window, new AskingPolicy());

        Assert.That(answer.IsError, Is.True);
        Assert.That(Text(answer), Does.StartWith("not run").And.Contain(words).And.Not.Contain("secret"));
        Assert.That(Seen, Is.Empty);
    }

    #endregion
}
