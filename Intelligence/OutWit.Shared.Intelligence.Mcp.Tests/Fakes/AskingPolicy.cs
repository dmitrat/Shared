using OutWit.Shared.Intelligence.Tools.Interfaces;
using OutWit.Shared.Intelligence.Tools.Model;

namespace OutWit.Shared.Intelligence.Mcp.Tests.Fakes;

/// <summary>
/// Reads run; anything else wants a person's approval, and runs with it.
/// </summary>
public sealed class AskingPolicy : IIntelligenceToolPolicy
{
    #region IIntelligenceToolPolicy

    public ValueTask<IntelligenceToolDecision> DecideAsync(IntelligenceToolCatalogEntry tool, IntelligenceToolInvocation invocation, CancellationToken cancellationToken)
    {
        lock (Decided)
            Decided.Add(invocation);

        return ValueTask.FromResult(tool.Definition.Effect == IntelligenceToolEffect.Read || invocation.Approval is not null && !IsStrict
            ? IntelligenceToolDecision.ALLOW
            : invocation.Approval is null ? IntelligenceToolDecision.RequireApproval("it removes the page") : IntelligenceToolDecision.Deny("not even with an approval"));
    }

    #endregion

    #region Properties

    public List<IntelligenceToolInvocation> Decided { get; } = [];

    public bool IsStrict { get; init; }

    #endregion
}
