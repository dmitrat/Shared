using OutWit.Shared.Intelligence.Agent.Interfaces;
using OutWit.Shared.Intelligence.Agent.Model;

namespace OutWit.Shared.Intelligence.Agent.Tests.Fakes;

/// <summary>
/// The application's state, always the same text at revision 7; counts how often it was asked.
/// </summary>
internal sealed class FixedState(string id, string text) : IIntelligenceContextProvider
{
    #region Functions

    public ValueTask<IntelligenceContextSnapshot?> GetContextAsync(string sessionId, CancellationToken cancellationToken)
    {
        Asked++;
        return new ValueTask<IntelligenceContextSnapshot?>(new IntelligenceContextSnapshot { ProviderId = Id, Revision = 7, Text = text });
    }

    #endregion

    #region Properties

    public string Id { get; } = id;

    public int Asked { get; private set; }

    #endregion
}
