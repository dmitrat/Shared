using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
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
    /// a session; a turn works on its copy, which becomes the session's with the history the turn leaves. What a message
    /// told is marked in it, so a session opened with a kept history goes on from there.
    /// </summary>
    internal sealed class IntelligenceAgentState
    {
        #region Constants

        private const string STATE = "The application's state now, as data:\n";

        private const string SAME = "The application's state has not changed since it was last told.";

        private const string UNCHANGED = "unchanged";

        private const string GONE = "not known now";

        private const int PRINT_LENGTH = 16;

        #endregion

        #region Fields

        // By the provider's id: the print of the text the model was last told of it.
        private readonly Dictionary<string, string> m_told = new(StringComparer.Ordinal);

        #endregion

        #region Functions

        /// <summary>
        /// What the messages of a history told: only what is still said in them, so one cut short tells the rest anew.
        /// </summary>
        /// <param name="history">The messages, in order.</param>
        /// <returns>The state told.</returns>
        public static IntelligenceAgentState Of(IReadOnlyList<IntelligenceMessage> history)
        {
            var state = new IntelligenceAgentState();
            foreach (var mark in history.SelectMany(message => message.Parts).OfType<IntelligenceTextPart>().Where(part => part.IsContext).Select(part => part.ContextMark))
                state.Take(mark);

            return state;
        }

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
            var mark = new JsonObject();
            var gone = new SortedSet<string>(m_told.Keys, StringComparer.Ordinal);
            var asked = new HashSet<string>(StringComparer.Ordinal);
            var seen = 0;
            foreach (var provider in providers)
            {
                var snapshot = await SnapshotAsync(provider, sessionId, logger, token).ConfigureAwait(false);
                var text = snapshot?.Text?.Trim();
                var key = KeyOf(provider, asked);
                if (snapshot is null || string.IsNullOrEmpty(text))
                    continue;

                seen++;
                gone.Remove(key);
                lines.Append('[').Append(snapshot.ProviderId).Append(" r").Append(snapshot.Revision).Append("] ");

                // The text decides, not the revision: a provider that forgets to count its changes is still told of rightly.
                var print = PrintOf(text);
                if (m_told.TryGetValue(key, out var told) && string.Equals(told, print, StringComparison.Ordinal))
                {
                    lines.Append(UNCHANGED).Append('\n');
                    continue;
                }

                // What the limit left no room for was not told, and is told as soon as there is.
                var room = Math.Max(limit - lines.Length, 0);
                lines.Append(IntelligenceAgentTurn.Cut(text, room)).Append('\n');
                mark[key] = room > 0 ? print : null;
            }

            foreach (var key in gone)
            {
                lines.Append('[').Append(key).Append("] ").Append(GONE).Append('\n');
                mark[key] = null;
            }

            if (lines.Length == 0)
                return (null, 0);

            if (mark.Count == 0)
                return (new IntelligenceTextPart(SAME) { IsContext = true }, seen);

            var said = new IntelligenceTextPart(STATE + lines.ToString().TrimEnd()) { IsContext = true, ContextMark = mark.ToJsonString() };
            Take(said.ContextMark);
            return (said, seen);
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

        // What a message marked as told: a print for what it said, nothing for what it said is not known. A mark that is not
        // one of these tells nothing, and the state is told anew.
        private void Take(string? mark)
        {
            if (mark is null)
                return;

            try
            {
                foreach (var (key, print) in JsonNode.Parse(mark) as JsonObject ?? [])
                {
                    if (print is JsonValue value && value.TryGetValue<string>(out var told))
                        m_told[key] = told;
                    else
                        m_told.Remove(key);
                }
            }
            catch (JsonException)
            {
            }
        }

        // The provider's id; a second provider of the same id has its place among them beside it.
        private static string KeyOf(IIntelligenceContextProvider provider, HashSet<string> asked)
        {
            var key = provider.Id;
            for (var place = 2; !asked.Add(key); place++)
                key = $"{provider.Id}#{place}";

            return key;
        }

        private static string PrintOf(string text)
        {
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..PRINT_LENGTH];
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
