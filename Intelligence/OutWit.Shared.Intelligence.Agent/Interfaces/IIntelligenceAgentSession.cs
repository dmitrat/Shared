using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using OutWit.Shared.Intelligence.Agent.Model;
using OutWit.Shared.Intelligence.Providers.Model;

namespace OutWit.Shared.Intelligence.Agent.Interfaces
{
    /// <summary>
    /// One conversation with a model that operates the application: its history, one turn at a time. A turn's events end
    /// with exactly one of TurnCompleted, TurnCancelled and TurnFailed, and the history it leaves is always well formed.
    /// The session owns no application data: the tools and the host do.
    /// </summary>
    public interface IIntelligenceAgentSession : IAsyncDisposable
    {
        /// <summary>
        /// Runs a turn.
        /// </summary>
        /// <param name="turn">What the person says.</param>
        /// <param name="cancellationToken">Cancels the turn: it ends with TurnCancelled, and no new tool call starts.</param>
        /// <returns>
        /// The turn's events, in order. The session is free for the next turn once the enumeration ends; a reader that
        /// stops early cancels the turn.
        /// </returns>
        /// <exception cref="ArgumentException">The turn says nothing: no text and no image.</exception>
        /// <exception cref="InvalidOperationException">A turn is already running, or the session is closed.</exception>
        IAsyncEnumerable<IntelligenceAgentEvent> RunTurnAsync(IntelligenceUserTurn turn, CancellationToken cancellationToken = default);

        /// <summary>
        /// Cancels the running turn, if one runs.
        /// </summary>
        void Cancel();

        /// <summary>The session's id.</summary>
        string Id { get; }

        /// <summary>Whether a turn runs.</summary>
        bool IsBusy { get; }

        /// <summary>The history: copies of its messages.</summary>
        IReadOnlyList<IntelligenceMessage> Transcript { get; }
    }
}
