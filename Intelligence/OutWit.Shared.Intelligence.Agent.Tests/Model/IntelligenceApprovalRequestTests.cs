using OutWit.Shared.Intelligence.Agent.Model;

namespace OutWit.Shared.Intelligence.Agent.Tests.Model;

/// <summary>
/// The proposal as a value: a copy is the same, and who asks counts as much as what is asked.
/// </summary>
[TestFixture]
public class IntelligenceApprovalRequestTests
{
    #region Tests

    [Test]
    public void ACopyIsTheSameAndEveryMemberCountsTest()
    {
        var request = Request();
        Action<IntelligenceApprovalRequest>[] changes =
        [
            other => other.ProposalId = "x", other => other.SessionId = "x", other => other.CallId = "x", other => other.ToolName = "x", other => other.Arguments = "x",
            other => other.Reason = "x", other => other.Origin = "x", other => other.Caller = "x"
        ];

        Assert.That(request.Clone().Is(request), Is.True);
        foreach (var change in changes)
        {
            var other = Request();
            change(other);
            Assert.That(other.Is(request), Is.False);
            Assert.That(other.Clone().Is(other), Is.True);
        }
    }

    #endregion

    #region Tools

    private static IntelligenceApprovalRequest Request()
    {
        return new IntelligenceApprovalRequest { ProposalId = "1", SessionId = "s", CallId = "c", ToolName = "t", Arguments = "{}", Reason = "r", Origin = "mcp", Caller = "an agent" };
    }

    #endregion
}
