using System;
using System.Diagnostics;
using System.Threading;

namespace OutWit.Shared.Intelligence.Clock
{
    /// <summary>
    /// The time of a turn or of a call: the token that ends it when its time is spent, stopped while a person is asked, so
    /// their time is theirs. A time the timer cannot hold (zero, negative, longer than about 49 days, the largest
    /// span) is no limit at all.
    /// </summary>
    internal sealed class PausableClock : IDisposable
    {
        #region Constants

        private static readonly TimeSpan LONGEST = TimeSpan.FromMilliseconds(uint.MaxValue - 2d);

        #endregion

        #region Fields

        private readonly CancellationTokenSource m_timeout;

        private readonly TimeSpan? m_limit;

        private readonly Stopwatch m_running = new();

        private readonly object m_lock = new();

        private int m_paused;

        #endregion

        #region Constructors

        /// <summary>
        /// Starts the clock.
        /// </summary>
        /// <param name="outer">The token of whoever wants it done, which no clock stops.</param>
        /// <param name="limit">How long it may take.</param>
        public PausableClock(CancellationToken outer, TimeSpan limit)
        {
            Outer = outer;
            m_timeout = CancellationTokenSource.CreateLinkedTokenSource(outer);
            m_limit = limit > TimeSpan.Zero && limit <= LONGEST ? limit : null;
            m_running.Start();
            Arm();
        }

        #endregion

        #region Functions

        /// <summary>
        /// Stops the clock while a person is asked; <see cref="Resume"/> starts it again where it stood.
        /// </summary>
        public void Pause()
        {
            lock (m_lock)
            {
                if (m_paused++ > 0)
                    return;

                m_running.Stop();
                m_timeout.CancelAfter(Timeout.InfiniteTimeSpan);
            }
        }

        /// <summary>
        /// Starts the clock again with the time that was left.
        /// </summary>
        public void Resume()
        {
            lock (m_lock)
            {
                if (--m_paused > 0)
                    return;

                m_running.Start();
                Arm();
            }
        }

        private void Arm()
        {
            if (m_limit is not { } limit || m_timeout.IsCancellationRequested)
                return;

            // Even a time already spent ends on the timer: what a cancellation runs at once never runs under the lock here.
            var left = limit - m_running.Elapsed;
            m_timeout.CancelAfter(left > TimeSpan.Zero ? left : TimeSpan.Zero);
        }

        #endregion

        #region IDisposable

        /// <inheritdoc />
        public void Dispose()
        {
            m_timeout.Dispose();
        }

        #endregion

        #region Properties

        /// <summary>The token no clock stops: a person's decision is still cancelled by it.</summary>
        public CancellationToken Outer { get; }

        /// <summary>Cancelled with <see cref="Outer"/>, or when the time is spent.</summary>
        public CancellationToken Token => m_timeout.Token;

        /// <summary>Whether the time is spent (and not that it was cancelled).</summary>
        public bool IsSpent => m_timeout.IsCancellationRequested && !Outer.IsCancellationRequested;

        #endregion
    }
}
