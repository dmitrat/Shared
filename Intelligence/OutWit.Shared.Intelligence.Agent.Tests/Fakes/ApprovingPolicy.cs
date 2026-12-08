using OutWit.Shared.Intelligence.Tools.Interfaces;
using OutWit.Shared.Intelligence.Tools.Model;

namespace OutWit.Shared.Intelligence.Agent.Tests.Fakes;

/// <summary>
/// Wants approval for every call, and allows the one that carries it.
/// </summary>
internal sealed class ApprovingPolicy : IIntelligenceToolPolicy
{
    #region Functions

    public ValueTask<IntelligenceToolDecision> DecideAsync(IntelligenceToolCatalogEntry tool, IntelligenceToolInvocation invocation, CancellationToken cancellationToken)
    {
        return new ValueTask<IntelligenceToolDecision>(invocation.Approval is null ? IntelligenceToolDecision.RequireApproval("a person decides") : IntelligenceToolDecision.ALLOW);
    }

    #endregion
}
