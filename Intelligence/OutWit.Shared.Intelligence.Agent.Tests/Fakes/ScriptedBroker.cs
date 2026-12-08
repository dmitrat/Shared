using OutWit.Shared.Intelligence.Agent.Interfaces;
using OutWit.Shared.Intelligence.Agent.Model;
using OutWit.Shared.Intelligence.Tools.Model;

namespace OutWit.Shared.Intelligence.Agent.Tests.Fakes;

/// <summary>
/// A person who answers every proposal the same way, after thinking for a while if told to.
/// </summary>
internal sealed class ScriptedBroker(ScriptedBroker.Answer answer) : IIntelligenceApprovalBroker
{
    #region Nested

    public enum Answer
    {
        Approve,
        Decline,
        AnotherProposal
    }

    #endregion

    #region Functions

    public async ValueTask<IntelligenceToolApproval?> AskAsync(IntelligenceApprovalRequest request, CancellationToken cancellationToken)
    {
        Asked.Add(request);
        if (Thinking is { } thinking)
            await Task.Delay(thinking, cancellationToken);

        return answer switch
        {
            Answer.Approve => new IntelligenceToolApproval { ProposalId = request.ProposalId, ApprovedBy = "tester", ApprovedAtUtc = DateTime.UtcNow },
            Answer.AnotherProposal => new IntelligenceToolApproval { ProposalId = "another", ApprovedBy = "tester", ApprovedAtUtc = DateTime.UtcNow },
            _ => null
        };
    }

    #endregion

    #region Properties

    public List<IntelligenceApprovalRequest> Asked { get; } = [];

    public TimeSpan? Thinking { get; init; }

    #endregion
}
