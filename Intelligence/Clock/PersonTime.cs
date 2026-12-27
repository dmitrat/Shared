using System;
using System.Collections.Generic;
using System.Threading;
using OutWit.Shared.Intelligence.Tools.Interfaces;

namespace OutWit.Shared.Intelligence.Clock
{
    /// <summary>
    /// The time of a person asked while a call runs: the clocks stand from the first question to the last answer, and
    /// whoever else measures the call is told. Once the call ended it stops no clock any more, and a question its tool left
    /// open is taken for answered.
    /// </summary>
    internal sealed class PersonTime : IIntelligencePersonTime, IDisposable
    {
        #region Fields

        private readonly IIntelligencePersonTime? m_outer;

        private readonly IReadOnlyList<PausableClock> m_clocks;

        private readonly object m_lock = new();

        private IDisposable? m_told;

        private int m_asked;

        private bool m_isClosed;

        #endregion

        #region Constructors

        /// <summary>
        /// Creates the time of one call.
        /// </summary>
        /// <param name="outer">Who else measures the call; null for no one.</param>
        /// <param name="clocks">The clocks that stand while a person is asked.</param>
        public PersonTime(IIntelligencePersonTime? outer, params PausableClock[] clocks)
        {
            m_outer = outer;
            m_clocks = clocks;
        }

        #endregion

        #region Functions

        private void Answered()
        {
            lock (m_lock)
            {
                if (!m_isClosed && --m_asked == 0)
                    GoOn();
            }
        }

        private void GoOn()
        {
            foreach (var clock in m_clocks)
                clock.Resume();

            m_told?.Dispose();
            m_told = null;
        }

        #endregion

        #region IIntelligencePersonTime

        /// <inheritdoc />
        public IDisposable PersonIsAsked()
        {
            lock (m_lock)
            {
                if (m_isClosed)
                    return new Question(null);

                if (m_asked++ == 0)
                {
                    foreach (var clock in m_clocks)
                        clock.Pause();

                    m_told = m_outer?.PersonIsAsked();
                }

                return new Question(this);
            }
        }

        #endregion

        #region IDisposable

        /// <inheritdoc />
        public void Dispose()
        {
            lock (m_lock)
            {
                if (m_isClosed)
                    return;

                m_isClosed = true;
                if (m_asked > 0)
                    GoOn();
            }
        }

        #endregion

        #region Nested

        // One question: answered once, however often it is disposed.
        private sealed class Question(PersonTime? time) : IDisposable
        {
            private PersonTime? m_time = time;

            public void Dispose()
            {
                Interlocked.Exchange(ref m_time, null)?.Answered();
            }
        }

        #endregion
    }
}
