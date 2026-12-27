using OutWit.Shared.Intelligence.Tools.Interfaces;
using OutWit.Shared.Intelligence.Tools.Model;

namespace OutWit.Shared.Intelligence.Agent.Tests.Fakes;

/// <summary>
/// A policy that allows no call.
/// </summary>
internal sealed class DenyingPolicy : IIntelligenceToolPolicy
{
    #region Functions

    public ValueTask<IntelligenceToolDecision> DecideAsync(IntelligenceToolCatalogEntry tool, IntelligenceToolInvocation invocation, CancellationToken cancellationToken)
    {
        return new ValueTask<IntelligenceToolDecision>(IntelligenceToolDecision.Deny("not here"));
    }

    #endregion
}
