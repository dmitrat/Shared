using System.Threading;
using System.Threading.Tasks;
using OutWit.Shared.Intelligence.Agent.Model;

namespace OutWit.Shared.Intelligence.Agent.Interfaces
{
    /// <summary>
    /// Part of the application that says what it shows now: the active page, a selection, a filter. Asked at the start of
    /// every turn, so the model sees the live state, not what the conversation last said of it.
    /// </summary>
    public interface IIntelligenceContextProvider
    {
        /// <summary>
        /// The provider's id.
        /// </summary>
        string Id { get; }

        /// <summary>
        /// The state now.
        /// </summary>
        /// <param name="sessionId">The session asking.</param>
        /// <param name="cancellationToken">Cancels the reading.</param>
        /// <returns>The snapshot; null when there is nothing to say.</returns>
        ValueTask<IntelligenceContextSnapshot?> GetContextAsync(string sessionId, CancellationToken cancellationToken);
    }
}
