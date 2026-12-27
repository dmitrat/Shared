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
    /// becomes the session's when the turn ends. The tools offered are those of the moment it opened. The tool calls its
    /// turns started are followed until they return: the next call waits for them, and closing the session returns only
    /// once none runs.
    /// </summary>
    internal sealed class IntelligenceAgentSession : IIntelligenceAgentSession
    {
        #region Fields

        private readonly IntelligenceAgentSessionOptions m_options;

        private readonly IntelligenceAgentOffer m_offer;

        private readonly IIntelligenceToolDispatcher m_dispatcher;

        private readonly ILogger? m_logger;

        private readonly object m_lock = new();

        private readonly IntelligenceAgentOperations m_operations = new();

        private readonly IntelligenceAgentRoom m_room;

        private IntelligenceAgentHistory m_history;

        private CancellationTokenSource? m_running;

        private Task? m_turn;

        private IntelligenceAgentQueue? m_queue;

        private bool m_isClosed;

        #endregion

        #region Constructors

        public IntelligenceAgentSession(IntelligenceAgentSessionOptions options, IIntelligenceToolRegistry registry, IIntelligenceToolDispatcher dispatcher, ILogger? logger)
        {
            m_options = options;
            m_offer = new IntelligenceAgentOffer(registry, options);
            m_room = new IntelligenceAgentRoom(options);
            m_dispatcher = dispatcher;
            m_logger = logger;
            m_history = IntelligenceAgentHistory.Of(options.History);
            Id = string.IsNullOrWhiteSpace(options.SessionId) ? Guid.NewGuid().ToString("N") : options.SessionId;
        }

        #endregion

        #region Tools

        // A turn, whoever begins it.
        private async IAsyncEnumerable<IntelligenceAgentEvent> RunAsync(IntelligenceAgentWords words, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            if (words.IsNothing)
                throw new ArgumentException("a turn says something: text or an image");

            // The turn is started and made known in one step: a close that comes at any moment finds it and waits for it.
            CancellationTokenSource running;
            Task<IntelligenceAgentHistory?> task;
            var events = Channel.CreateUnbounded<IntelligenceAgentEvent>(new UnboundedChannelOptions { SingleReader = true });
            lock (m_lock)
            {
                if (m_isClosed)
                    throw new InvalidOperationException("the session is closed");

                if (m_running is not null)
                    throw new InvalidOperationException("a turn is already running in this session");

                running = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                var history = m_history.Clone();
                var queue = new IntelligenceAgentQueue();
                var work = new IntelligenceAgentTurn(m_options, m_offer, m_dispatcher, m_operations, m_room, m_logger, Id, history, words, queue, events.Writer);
                var token = running.Token;
                task = Task.Run(() => work.RunAsync(token, cancellationToken), CancellationToken.None);
                m_running = running;
                m_turn = task;
                m_queue = queue;
            }

            // Whatever becomes of the turn, its reader is let go.
            _ = task.ContinueWith(_ => events.Writer.TryComplete(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

            try
            {
                await foreach (var item in events.Reader.ReadAllAsync(CancellationToken.None).ConfigureAwait(false))
                    yield return item;
            }
            finally
            {
                // A reader that stopped early cancels the turn: nothing runs that no one follows. A closed session keeps
                // nothing of it, and a turn that broke or that the model never answered leaves the transcript as it was;
                // either way the session is free.
                CancelQuietly(running);
                IntelligenceAgentHistory? left = null;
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
                            m_history = left;

                        m_running = null;
                        m_turn = null;
                        m_queue = null;
                    }

                    running.Dispose();
                }
            }
        }

        private bool TryAdd(IntelligenceAgentWords words)
        {
            if (words.IsNothing)
                throw new ArgumentException("words added to a turn say something: text or an image");

            IntelligenceAgentQueue? queue;
            lock (m_lock)
                queue = m_isClosed ? null : m_queue;

            return queue?.TryAdd(words) ?? false;
        }

        // A turn's source is let go when its turn ends, which may be just as someone cancels it: then there is nothing left
        // to cancel.
        private static void CancelQuietly(CancellationTokenSource? running)
        {
            try
            {
                running?.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        #endregion

        #region IIntelligenceAgentSession

        /// <inheritdoc />
        public IAsyncEnumerable<IntelligenceAgentEvent> RunTurnAsync(IntelligenceUserTurn turn, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(turn);
            return RunAsync(IntelligenceAgentWords.Of(turn), cancellationToken);
        }

        /// <inheritdoc />
        public IAsyncEnumerable<IntelligenceAgentEvent> RunTurnAsync(IntelligenceHostTurn turn, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(turn);
            return RunAsync(IntelligenceAgentWords.Of(turn), cancellationToken);
        }

        /// <inheritdoc />
        public bool TryAdd(IntelligenceUserTurn turn)
        {
            ArgumentNullException.ThrowIfNull(turn);
            return TryAdd(IntelligenceAgentWords.Of(turn));
        }

        /// <inheritdoc />
        public bool TryAdd(IntelligenceHostTurn turn)
        {
            ArgumentNullException.ThrowIfNull(turn);
            return TryAdd(IntelligenceAgentWords.Of(turn));
        }

        /// <inheritdoc />
        public void Cancel()
        {
            // Cancelled outside the lock: what a cancellation runs at once never waits on the session.
            CancellationTokenSource? running;
            lock (m_lock)
                running = m_running;

            CancelQuietly(running);
        }

        /// <inheritdoc />
        public async ValueTask DisposeAsync()
        {
            Task? turn;
            CancellationTokenSource? running;
            lock (m_lock)
            {
                m_isClosed = true;
                m_history = new IntelligenceAgentHistory();
                running = m_running;
                turn = m_turn;
            }

            CancelQuietly(running);

            // Closed means stopped: no tool of a turn of this session runs once this returns, the ones that do not heed
            // the cancellation included.
            if (turn is not null)
                await turn.ContinueWith(_ => { }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default).ConfigureAwait(false);

            await m_operations.SettledAsync(CancellationToken.None).ConfigureAwait(false);
        }

        /// <inheritdoc />
        public string Id { get; }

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
                    return m_history.Messages.Select(message => message.Clone()).ToList();
            }
        }

        #endregion
    }
}
