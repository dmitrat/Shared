using OutWit.Shared.Intelligence.Agent.Interfaces;
using OutWit.Shared.Intelligence.Agent.Model;

namespace OutWit.Shared.Intelligence.Agent.Tests.Fakes;

/// <summary>
/// The application's state as the test sets it: a text, nothing (null), or a failure.
/// </summary>
internal sealed class ChangingState(string id) : IIntelligenceContextProvider
{
    #region Functions

    public ValueTask<IntelligenceContextSnapshot?> GetContextAsync(string sessionId, CancellationToken cancellationToken)
    {
        if (IsFailing)
            throw new InvalidOperationException("the state cannot be read");

        return new ValueTask<IntelligenceContextSnapshot?>(Text is null ? null : new IntelligenceContextSnapshot { ProviderId = Id, Revision = Revision, Text = Text });
    }

    #endregion

    #region Properties

    public string Id { get; } = id;

    public string? Text { get; set; }

    public long Revision { get; set; }

    public bool IsFailing { get; set; }

    #endregion
}
