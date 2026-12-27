using OutWit.Shared.Intelligence.Providers.Interfaces;
using OutWit.Shared.Intelligence.Providers.Model;

namespace OutWit.Shared.Intelligence.Agent.Tests.Fakes;

/// <summary>
/// A scripted provider that also says what it knows of its model, and counts how often it was asked.
/// </summary>
internal sealed class ScriptedCatalog : ScriptedProvider, IIntelligenceModelCatalog
{
    #region IIntelligenceModelCatalog

    public Task<IntelligenceModelList> ListAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<IntelligenceModelInfo?> FindAsync(string? modelId, CancellationToken cancellationToken = default)
    {
        Asked.Add(modelId);
        return Task.FromResult(Model);
    }

    #endregion

    #region Properties

    public IntelligenceModelInfo? Model { get; set; }

    public List<string?> Asked { get; } = [];

    #endregion
}
