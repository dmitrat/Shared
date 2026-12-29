using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Channels;
using OutWit.Shared.Intelligence.Agent.Model;
using OutWit.Shared.Intelligence.Providers.Model;

namespace OutWit.Shared.Intelligence.Agent
{
    /// <summary>
    /// The events of one turn on their way to its reader: named for the session and the turn, numbered and written as one
    /// step, so a tool's progress said from two threads still arrives in its order. Nothing follows the terminal event: a
    /// tool that goes on after its turn ended says nothing more in it. The tokens the turn spent are counted here, for that
    /// last event to say.
    /// </summary>
    internal sealed class IntelligenceAgentTurnEvents
    {
        #region Fields

        private readonly string m_sessionId;

        private readonly ChannelWriter<IntelligenceAgentEvent> m_writer;

        private readonly object m_lock = new();

        private readonly List<IntelligenceUsage> m_usage = [];

        private bool m_isEnded;

        private long m_sequence;

        #endregion

        #region Constructors

        public IntelligenceAgentTurnEvents(string sessionId, ChannelWriter<IntelligenceAgentEvent> writer)
        {
            m_sessionId = sessionId;
            m_writer = writer;
        }

        #endregion

        #region Functions

        /// <summary>
        /// Says what happened.
        /// </summary>
        /// <param name="kind">What.</param>
        /// <param name="text">Its words.</param>
        public void Tell(IntelligenceAgentEventKind kind, string? text = null)
        {
            Tell(new IntelligenceAgentEvent { Kind = kind, Text = text });
        }

        /// <summary>
        /// Says what happened to a tool call.
        /// </summary>
        /// <param name="kind">What.</param>
        /// <param name="call">The call.</param>
        /// <param name="text">Its words.</param>
        public void Tell(IntelligenceAgentEventKind kind, IntelligenceToolCallPart call, string? text = null)
        {
            Tell(new IntelligenceAgentEvent { Kind = kind, Text = text, ToolName = call.Name, CallId = call.CallId });
        }

        /// <summary>
        /// Says an event, named and numbered here.
        /// </summary>
        /// <param name="item">The event.</param>
        public void Tell(IntelligenceAgentEvent item)
        {
            lock (m_lock)
            {
                if (m_isEnded)
                    return;

                m_isEnded = item.Kind is IntelligenceAgentEventKind.TurnCompleted or IntelligenceAgentEventKind.TurnCancelled or IntelligenceAgentEventKind.TurnFailed;
                item.SessionId = m_sessionId;
                item.TurnId = TurnId;
                item.Sequence = m_sequence++;
                m_writer.TryWrite(item);
            }
        }

        /// <summary>
        /// Counts the tokens of a request.
        /// </summary>
        /// <param name="usage">What the service said of them; null when nothing.</param>
        public void Spent(IntelligenceUsage? usage)
        {
            m_usage.Add(usage ?? new IntelligenceUsage());
        }

        /// <summary>
        /// Nothing more comes: the reader is let go.
        /// </summary>
        public void Complete()
        {
            m_writer.TryComplete();
        }

        // A count any request did not give is not known for the turn.
        private int? Total(Func<IntelligenceUsage, int?> count)
        {
            return m_usage.Count == 0 || m_usage.Any(usage => count(usage) is null) ? null : m_usage.Sum(usage => count(usage) ?? 0);
        }

        #endregion

        #region Properties

        /// <summary>
        /// The turn's id.
        /// </summary>
        public string TurnId { get; } = Guid.NewGuid().ToString("N");

        /// <summary>
        /// The tokens the turn spent.
        /// </summary>
        public IntelligenceUsage Usage => new()
        {
            InputTokens = Total(usage => usage.InputTokens), OutputTokens = Total(usage => usage.OutputTokens),
            CachedInputTokens = Total(usage => usage.CachedInputTokens), CacheWriteInputTokens = Total(usage => usage.CacheWriteInputTokens), ReasoningTokens = Total(usage => usage.ReasoningTokens)
        };

        #endregion
    }
}
