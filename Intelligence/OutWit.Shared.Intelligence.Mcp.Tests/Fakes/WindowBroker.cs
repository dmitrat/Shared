using OutWit.Shared.Intelligence.Agent.Interfaces;
using OutWit.Shared.Intelligence.Agent.Model;
using OutWit.Shared.Intelligence.Tools.Model;

namespace OutWit.Shared.Intelligence.Mcp.Tests.Fakes;

/// <summary>
/// The application's window: it shows each question and answers it as the test says.
/// </summary>
public sealed class WindowBroker(Func<IntelligenceApprovalRequest, CancellationToken, Task<IntelligenceToolApproval?>> answer) : IIntelligenceApprovalBroker
{
    #region Functions

    public static IntelligenceToolApproval Approval(IntelligenceApprovalRequest request)
    {
        return new IntelligenceToolApproval { ProposalId = request.ProposalId, ApprovedBy = "the person", ApprovedAtUtc = DateTime.UtcNow };
    }

    #endregion

    #region IIntelligenceApprovalBroker

    public async ValueTask<IntelligenceToolApproval?> AskAsync(IntelligenceApprovalRequest request, CancellationToken cancellationToken)
    {
        lock (Shown)
            Shown.Add(request);

        return await answer(request, cancellationToken);
    }

    #endregion

    #region Properties

    public List<IntelligenceApprovalRequest> Shown { get; } = [];

    #endregion
}
