using OutWit.Shared.Intelligence.Agent.Interfaces;
using OutWit.Shared.Intelligence.Agent.Model;

namespace OutWit.Shared.Intelligence.Agent.Tests.Fakes;

/// <summary>
/// The application's state from a provider that never answers and does not listen to its token.
/// </summary>
internal sealed class HangingState : IIntelligenceContextProvider
{
    #region Fields

    private readonly TaskCompletionSource<IntelligenceContextSnapshot?> m_never = new();

    #endregion

    #region Functions

    public ValueTask<IntelligenceContextSnapshot?> GetContextAsync(string sessionId, CancellationToken cancellationToken)
    {
        Asked.TrySetResult();
        return new ValueTask<IntelligenceContextSnapshot?>(m_never.Task);
    }

    #endregion

    #region Properties

    public string Id => "hanging";

    public TaskCompletionSource Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    #endregion
}
