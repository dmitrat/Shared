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
    /// with exactly one of TurnCompleted, TurnCancelled and TurnFailed, which is the last of them: every call proposed in the
    /// turn has ended in an event before it. The history a turn leaves is always well formed and is only added to: the
    /// application's state stays where it was said, and a turn the model never answered leaves the history exactly as it was.
    /// The session keeps nothing beyond its own life: the terminal event holds the messages its turn added, and a host that
    /// keeps them opens the conversation again with them (<see cref="IntelligenceAgentSessionOptions.History"/>). The session
    /// owns no application data: the tools and the host do. A tool call a cancelled turn stopped waiting for runs on until its tool returns: the
    /// session's next call waits for it, and disposing the session returns only once no call of it runs, so a tool that
    /// does not heed cancellation holds the disposal.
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
        /// Runs a turn the application begins, with no person's word in it: a long analysis is finished, go on.
        /// </summary>
        /// <param name="turn">What the application says.</param>
        /// <param name="cancellationToken">Cancels the turn, as a person's.</param>
        /// <returns>The turn's events, as of a person's turn.</returns>
        /// <exception cref="ArgumentException">The turn says nothing.</exception>
        /// <exception cref="InvalidOperationException">A turn is already running, or the session is closed.</exception>
        IAsyncEnumerable<IntelligenceAgentEvent> RunTurnAsync(IntelligenceHostTurn turn, CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException("this session runs a person's turns only");
        }

        /// <summary>
        /// Adds the person's words to the turn that runs: the model is told of them with its next request, after the answers of
        /// the tools it waits for, and answers them in the same turn, within its budget. What the model was not told of by the
        /// turn's end comes back with its last event (<see cref="IntelligenceAgentEvent.Untold"/>).
        /// </summary>
        /// <param name="turn">What the person says.</param>
        /// <returns>False when no turn runs, or the one that does asks the model no more: say it in the next turn.</returns>
        /// <exception cref="ArgumentException">The turn says nothing: no text and no image.</exception>
        bool TryAdd(IntelligenceUserTurn turn)
        {
            return false;
        }

        /// <summary>
        /// Adds the application's words to the turn that runs, as a person's are added.
        /// </summary>
        /// <param name="turn">What the application says.</param>
        /// <returns>False when no turn runs, or the one that does asks the model no more.</returns>
        /// <exception cref="ArgumentException">The turn says nothing.</exception>
        bool TryAdd(IntelligenceHostTurn turn)
        {
            return false;
        }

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
