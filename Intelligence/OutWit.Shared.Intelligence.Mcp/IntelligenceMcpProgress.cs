using System;
using System.Threading.Tasks;
using ModelContextProtocol;
using OutWit.Shared.Intelligence.Tools.Model;

namespace OutWit.Shared.Intelligence.Mcp
{
    /// <summary>
    /// A call's steps as the protocol's progress notifications: in the order said, one after another, and all of them before
    /// the call's answer. The number of a notification rises with every one, as the protocol asks: it is the share in
    /// hundredths, and where the share did not move a little above the last. The same words at the same share are said once,
    /// and a stream of shares at most every <see cref="PACE"/>.
    /// </summary>
    internal sealed class IntelligenceMcpProgress : IProgress<IntelligenceToolStep>
    {
        #region Constants

        /// <summary>The notifications' total: the work done.</summary>
        public const double TOTAL = 100;

        /// <summary>How often a step that only moves the share is told.</summary>
        public static readonly TimeSpan PACE = TimeSpan.FromMilliseconds(500);

        // Where the share does not move, the number still rises: by so little that it never passes the next share.
        private const double RISE = 0.0001;

        #endregion

        #region Fields

        private readonly Func<ProgressNotificationValue, Task> m_send;

        private readonly TimeProvider m_time;

        private readonly object m_lock = new();

        private Task m_sending = Task.CompletedTask;

        private double m_last;

        private string? m_words;

        private long m_told;

        #endregion

        #region Constructors

        /// <summary>
        /// Creates the progress of one call.
        /// </summary>
        /// <param name="send">Sends one notification to the client.</param>
        /// <param name="time">The clock; the system's when null.</param>
        public IntelligenceMcpProgress(Func<ProgressNotificationValue, Task> send, TimeProvider? time = null)
        {
            m_send = send;
            m_time = time ?? TimeProvider.System;
        }

        #endregion

        #region Functions

        /// <summary>
        /// Says the last step again, so that a client that counts the time since it heard of the call goes on waiting.
        /// </summary>
        public void Pulse()
        {
            lock (m_lock)
                Tell(m_last + RISE, m_words);
        }

        /// <summary>
        /// Waits until every step said is sent: called before the answer goes, and no step is said after it.
        /// </summary>
        /// <returns>A task that ends with the last notification.</returns>
        public Task DrainAsync()
        {
            lock (m_lock)
                return m_sending;
        }

        #endregion

        #region Tools

        private void Tell(double number, string? words)
        {
            m_last = number;
            m_words = words;
            m_told = m_time.GetTimestamp();
            m_sending = SendAfterAsync(m_sending, new ProgressNotificationValue { Progress = (float)number, Total = (float)TOTAL, Message = words });
        }

        private async Task SendAfterAsync(Task before, ProgressNotificationValue value)
        {
            await before.ConfigureAwait(false);
            try
            {
                await m_send(value).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // A client that has gone is the session's to notice; its call goes on to its answer.
            }
        }

        #endregion

        #region IProgress

        /// <inheritdoc />
        public void Report(IntelligenceToolStep value)
        {
            ArgumentNullException.ThrowIfNull(value);

            lock (m_lock)
            {
                var isSaid = string.Equals(value.Words, m_words, StringComparison.Ordinal);
                var number = Math.Clamp(value.Share ?? 0, 0, 1) * TOTAL;
                if (isSaid && (number <= m_last || m_time.GetElapsedTime(m_told) < PACE))
                    return;

                Tell(Math.Max(number, m_last + RISE), value.Words);
            }
        }

        #endregion
    }
}
