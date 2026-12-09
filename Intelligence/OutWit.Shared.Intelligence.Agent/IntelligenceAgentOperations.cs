using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace OutWit.Shared.Intelligence.Agent
{
    /// <summary>
    /// The tool calls of a session that have not returned. A turn that ends (cancelled, out of time) stops waiting for
    /// the call it was running, but the call goes on until its tool returns, whether the tool heeds the cancellation or
    /// not: the session's next call waits for it and the session's close waits for it, so the tools of one session never
    /// run side by side and a closed session runs none.
    /// </summary>
    internal sealed class IntelligenceAgentOperations
    {
        #region Fields

        private readonly object m_lock = new();

        private readonly HashSet<Task> m_running = [];

        #endregion

        #region Functions

        /// <summary>
        /// Follows a call until it returns.
        /// </summary>
        /// <param name="operation">The call.</param>
        /// <returns>The same call.</returns>
        public Task<T> Track<T>(Task<T> operation)
        {
            lock (m_lock)
                m_running.Add(operation);

            // Its end is observed here, whoever stopped waiting for it: a fault of a call nobody waits for is not lost
            // to the finalizer.
            _ = operation.ContinueWith(done =>
            {
                _ = done.Exception;
                lock (m_lock)
                    m_running.Remove(done);
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

            return operation;
        }

        /// <summary>
        /// Waits until every call followed now has returned, however it ended.
        /// </summary>
        /// <param name="cancellationToken">Stops the wait, never the calls.</param>
        /// <returns>The wait.</returns>
        public Task SettledAsync(CancellationToken cancellationToken)
        {
            Task[] running;
            lock (m_lock)
                running = m_running.ToArray();

            if (running.Length == 0)
                return Task.CompletedTask;

            var settled = Task.WhenAll(running.Select(task => task.ContinueWith(_ => { }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default)));
            return cancellationToken.CanBeCanceled ? settled.WaitAsync(cancellationToken) : settled;
        }

        #endregion

        #region Properties

        /// <summary>
        /// How many calls have not returned.
        /// </summary>
        public int Count
        {
            get
            {
                lock (m_lock)
                    return m_running.Count;
            }
        }

        #endregion
    }
}
