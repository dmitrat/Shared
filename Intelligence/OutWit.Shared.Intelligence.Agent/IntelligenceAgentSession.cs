using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using OutWit.Shared.Intelligence.Agent.Interfaces;
using OutWit.Shared.Intelligence.Agent.Model;
using OutWit.Shared.Intelligence.Providers.Model;
using OutWit.Shared.Intelligence.Tools.Interfaces;

namespace OutWit.Shared.Intelligence.Agent
{
    /// <summary>
    /// A session: its history and its one running turn. A turn runs on its own and tells its events through a channel,
    /// so a tool's progress, said from wherever the tool runs, arrives in order with the rest; the history it leaves
    /// becomes the session's when the turn ends.
    /// </summary>
    internal sealed class IntelligenceAgentSession : IIntelligenceAgentSession
    {
        #region Fields

        private readonly IntelligenceAgentSessionOptions m_options;

        private readonly IIntelligenceToolRegistry m_registry;

        private readonly IIntelligenceToolDispatcher m_dispatcher;

        private readonly ILogger? m_logger;

        private readonly object m_lock = new();

        private List<IntelligenceMessage> m_transcript = [];

        private CancellationTokenSource? m_running;

        private Task? m_turn;

        private bool m_isClosed;

        #endregion

        #region Constructors

        public IntelligenceAgentSession(IntelligenceAgentSessionOptions options, IIntelligenceToolRegistry registry, IIntelligenceToolDispatcher dispatcher, ILogger? logger)
        {
            m_options = options;
            m_registry = registry;
            m_dispatcher = dispatcher;
            m_logger = logger;
        }

        #endregion

        #region IIntelligenceAgentSession

        /// <inheritdoc />
        public async IAsyncEnumerable<IntelligenceAgentEvent> RunTurnAsync(IntelligenceUserTurn turn, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(turn);
            if (string.IsNullOrWhiteSpace(turn.Text) && turn.Images.Count == 0)
                throw new ArgumentException("a turn says something: text or an image", nameof(turn));

            CancellationTokenSource running;
            List<IntelligenceMessage> history;
            lock (m_lock)
            {
                if (m_isClosed)
                    throw new InvalidOperationException("the session is closed");

                if (m_running is not null)
                    throw new InvalidOperationException("a turn is already running in this session");

                running = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                m_running = running;
                history = m_transcript.Select(message => message.Clone()).ToList();
            }

            var events = Channel.CreateUnbounded<IntelligenceAgentEvent>(new UnboundedChannelOptions { SingleReader = true });
            var work = new IntelligenceAgentTurn(m_options, m_registry, m_dispatcher, m_logger, Id, history, turn, events.Writer);
            var task = Task.Run(() => work.RunAsync(running.Token, cancellationToken), CancellationToken.None);

            // Whatever becomes of the turn, its reader is let go.
            _ = task.ContinueWith(_ => events.Writer.TryComplete(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            lock (m_lock)
                m_turn = task;

            try
            {
                await foreach (var item in events.Reader.ReadAllAsync(CancellationToken.None).ConfigureAwait(false))
                    yield return item;
            }
            finally
            {
                // A reader that stopped early cancels the turn: nothing runs that no one follows. A closed session keeps
                // nothing of it, and a turn that broke leaves the transcript as it was; either way the session is free.
                running.Cancel();
                List<IntelligenceMessage>? left = null;
                try
                {
                    left = await task.ConfigureAwait(false);
                }
                catch (Exception exception)
                {
                    m_logger?.LogError(exception, "an agent's turn broke (session {SessionId})", Id);
                }
                finally
                {
                    lock (m_lock)
                    {
                        if (left is not null && !m_isClosed)
                            m_transcript = left;

                        m_running = null;
                        m_turn = null;
                    }

                    running.Dispose();
                }
            }
        }

        /// <inheritdoc />
        public void Cancel()
        {
            lock (m_lock)
                m_running?.Cancel();
        }

        /// <inheritdoc />
        public async ValueTask DisposeAsync()
        {
            Task? turn;
            lock (m_lock)
            {
                m_isClosed = true;
                m_running?.Cancel();
                m_transcript = [];
                turn = m_turn;
            }

            // Closed means stopped: no tool of a turn of this session runs once this returns.
            if (turn is not null)
                await turn.ContinueWith(_ => { }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default).ConfigureAwait(false);
        }

        /// <inheritdoc />
        public string Id { get; } = Guid.NewGuid().ToString("N");

        /// <inheritdoc />
        public bool IsBusy
        {
            get
            {
                lock (m_lock)
                    return m_running is not null;
            }
        }

        /// <inheritdoc />
        public IReadOnlyList<IntelligenceMessage> Transcript
        {
            get
            {
                lock (m_lock)
                    return m_transcript.Select(message => message.Clone()).ToList();
            }
        }

        #endregion
    }
}
