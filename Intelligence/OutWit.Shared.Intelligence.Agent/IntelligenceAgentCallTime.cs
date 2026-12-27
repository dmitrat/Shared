using System;
using System.Threading;
using OutWit.Shared.Intelligence.Clock;
using OutWit.Shared.Intelligence.Tools.Interfaces;

namespace OutWit.Shared.Intelligence.Agent
{
    /// <summary>
    /// The time of one tool call. It is the turn's, unless the tool has a limit of its own: then the turn's clock stands
    /// while the call runs within it. Past that limit the turn's clock goes on, so a tool that does not heed the
    /// dispatcher's cancellation holds the turn no longer than the turn's own budget.
    /// </summary>
    internal sealed class IntelligenceAgentCallTime : IDisposable
    {
        #region Fields

        private readonly PausableClock m_turn;

        private readonly PausableClock? m_own;

        private readonly PersonTime m_person;

        private readonly CancellationTokenRegistration m_spent;

        private int m_isStanding;

        #endregion

        #region Constructors

        /// <summary>
        /// Starts the call's time.
        /// </summary>
        /// <param name="turn">The turn's clock.</param>
        /// <param name="limit">The tool's own limit; null when it has none.</param>
        public IntelligenceAgentCallTime(PausableClock turn, TimeSpan? limit)
        {
            m_turn = turn;
            if (limit is not { } own)
            {
                m_person = new PersonTime(null, turn);
                return;
            }

            m_own = new PausableClock(turn.Outer, own);
            m_person = new PersonTime(null, turn, m_own);
            m_isStanding = 1;
            turn.Pause();
            m_spent = m_own.Token.Register(GoOn);
        }

        #endregion

        #region Functions

        private void GoOn()
        {
            if (Interlocked.Exchange(ref m_isStanding, 0) == 1)
                m_turn.Resume();
        }

        #endregion

        #region IDisposable

        /// <inheritdoc />
        public void Dispose()
        {
            m_person.Dispose();
            m_spent.Dispose();
            GoOn();
            m_own?.Dispose();
        }

        #endregion

        #region Properties

        /// <summary>
        /// What the tool tells when it asks a person.
        /// </summary>
        public IIntelligencePersonTime Person => m_person;

        #endregion
    }
}
