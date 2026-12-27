using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using OutWit.Shared.Intelligence.Agent.Interfaces;
using OutWit.Shared.Intelligence.Agent.Model;
using OutWit.Shared.Intelligence.Providers.Model;

namespace OutWit.Shared.Intelligence.Agent
{
    /// <summary>
    /// What the model was told of the application's state, and what it is told now. The state stays in the history where
    /// it was said, so what was said is never taken back or changed: each turn adds what is new, says in a few words what
    /// has not changed, and names what is no longer there, or the model would go on from the old. One of these belongs to
    /// a session; a turn works on its copy, which becomes the session's with the history the turn leaves.
    /// </summary>
    internal sealed class IntelligenceAgentState
    {
        #region Constants

        private const string STATE = "The application's state now, as data:\n";

        private const string SAME = "The application's state has not changed since it was last told.";

        private const string UNCHANGED = "unchanged";

        private const string GONE = "not known now";

        #endregion

        #region Fields

        // By the provider's place in the session's options: the text it was last told with, and the name it said it under.
        private readonly Dictionary<int, (string Name, string Text)> m_told = [];

        #endregion

        #region Functions

        /// <summary>
        /// Reads the state and says what of it the model has not been told.
        /// </summary>
        /// <param name="providers">Where the state comes from, the same of every turn of the session.</param>
        /// <param name="sessionId">The session.</param>
        /// <param name="limit">The most characters of the state told at once.</param>
        /// <param name="logger">Where a provider's failure is logged.</param>
        /// <param name="token">Ends the reading.</param>
        /// <returns>What to say beside the person's words, null for nothing, and how many providers had something to say.</returns>
        public async Task<(IntelligenceTextPart? Said, int Seen)> ReadAsync(IReadOnlyList<IIntelligenceContextProvider> providers, string sessionId, int limit,
            ILogger? logger, CancellationToken token)
        {
            var lines = new StringBuilder();
            var seen = 0;
            var isChanged = false;
            for (var place = 0; place < providers.Count; place++)
            {
                var snapshot = await SnapshotAsync(providers[place], sessionId, logger, token).ConfigureAwait(false);
                var text = snapshot?.Text?.Trim();
                if (snapshot is null || string.IsNullOrEmpty(text))
                {
                    if (!m_told.Remove(place, out var gone))
                        continue;

                    isChanged = true;
                    lines.Append('[').Append(gone.Name).Append("] ").Append(GONE).Append('\n');
                    continue;
                }

                seen++;
                lines.Append('[').Append(snapshot.ProviderId).Append(" r").Append(snapshot.Revision).Append("] ");

                // The text decides, not the revision: a provider that forgets to count its changes is still told of rightly.
                if (m_told.TryGetValue(place, out var told) && string.Equals(told.Text, text, StringComparison.Ordinal))
                {
                    lines.Append(UNCHANGED).Append('\n');
                    continue;
                }

                // What the limit left no room for was not told, and is told as soon as there is.
                isChanged = true;
                var room = Math.Max(limit - lines.Length, 0);
                lines.Append(IntelligenceAgentTurn.Cut(text, room)).Append('\n');
                if (room > 0)
                    m_told[place] = (snapshot.ProviderId, text);
                else
                    m_told.Remove(place);
            }

            if (lines.Length == 0)
                return (null, 0);

            return (new IntelligenceTextPart(isChanged ? STATE + lines.ToString().TrimEnd() : SAME) { IsContext = true }, seen);
        }

        /// <summary>
        /// A copy a turn may change: what the turn told counts only once its history does.
        /// </summary>
        /// <returns>The copy.</returns>
        public IntelligenceAgentState Clone()
        {
            var copy = new IntelligenceAgentState();
            foreach (var pair in m_told)
                copy.m_told[pair.Key] = pair.Value;

            return copy;
        }

        // A provider that fails, or gives up on its own, is left out; the turn goes on without it.
        private static async Task<IntelligenceContextSnapshot?> SnapshotAsync(IIntelligenceContextProvider provider, string sessionId, ILogger? logger, CancellationToken token)
        {
            try
            {
                return await provider.GetContextAsync(sessionId, token).AsTask().WaitAsync(token).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OperationCanceledException || !token.IsCancellationRequested)
            {
                logger?.LogWarning(exception, "the context provider {Provider} failed", provider.Id);
                return null;
            }
        }

        #endregion
    }
}
