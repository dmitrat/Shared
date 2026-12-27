using System.Collections.Generic;

namespace OutWit.Shared.Intelligence.Agent
{
    /// <summary>
    /// What is said while a turn runs, waiting for the turn's next request to the model. A turn ends only with an empty
    /// queue it closes in the same step, or gives back what was left in it: nothing taken here is lost unsaid.
    /// </summary>
    internal sealed class IntelligenceAgentQueue
    {
        #region Fields

        private readonly object m_lock = new();

        private List<IntelligenceAgentWords> m_waiting = [];

        private bool m_isClosed;

        #endregion

        #region Functions

        /// <summary>
        /// Adds words for the turn's next request.
        /// </summary>
        /// <param name="words">The words.</param>
        /// <returns>False when the turn asks the model no more.</returns>
        public bool TryAdd(IntelligenceAgentWords words)
        {
            lock (m_lock)
            {
                if (m_isClosed)
                    return false;

                m_waiting.Add(words);
                return true;
            }
        }

        /// <summary>
        /// Takes what waits.
        /// </summary>
        /// <returns>The words, in the order they were said.</returns>
        public IReadOnlyList<IntelligenceAgentWords> Take()
        {
            lock (m_lock)
            {
                var waiting = m_waiting;
                m_waiting = [];
                return waiting;
            }
        }

        /// <summary>
        /// Closes the queue when nothing waits in it.
        /// </summary>
        /// <returns>Whether it is closed now; false when something waits.</returns>
        public bool TryClose()
        {
            lock (m_lock)
            {
                m_isClosed |= m_waiting.Count == 0;
                return m_isClosed;
            }
        }

        /// <summary>
        /// Closes the queue whatever waits in it.
        /// </summary>
        /// <returns>What waited.</returns>
        public IReadOnlyList<IntelligenceAgentWords> Close()
        {
            lock (m_lock)
                m_isClosed = true;

            return Take();
        }

        #endregion
    }
}
