using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace OutWit.Shared.Intelligence.Http
{
    /// <summary>
    /// The lines of a streamed answer (server-sent events, or JSON a line each), each ended by a line feed, a carriage
    /// return or both, as the formats allow. A line longer than its bound is refused while it is read, never held whole first.
    /// </summary>
    internal sealed class HttpLines
    {
        #region Constants

        private const int BUFFER_LENGTH = 8192;

        #endregion

        #region Fields

        private readonly TextReader m_reader;

        private readonly int m_maximumLength;

        private readonly char[] m_buffer = new char[BUFFER_LENGTH];

        private readonly StringBuilder m_line = new();

        private int m_position;

        private int m_count;

        private bool m_isAfterReturn;

        #endregion

        #region Constructors

        /// <summary>
        /// Reads the lines of a text.
        /// </summary>
        /// <param name="reader">The text.</param>
        /// <param name="maximumLength">The most characters a line may have.</param>
        public HttpLines(TextReader reader, int maximumLength)
        {
            m_reader = reader;
            m_maximumLength = maximumLength;
        }

        #endregion

        #region Functions

        /// <summary>
        /// The next line, without its end.
        /// </summary>
        /// <param name="cancellationToken">Cancels the read.</param>
        /// <returns>The line; null when the text ended (a last line without an end is still a line).</returns>
        /// <exception cref="InvalidDataException">The line is longer than its bound.</exception>
        public async ValueTask<string?> ReadLineAsync(CancellationToken cancellationToken)
        {
            m_line.Clear();
            while (true)
            {
                if (m_position == m_count)
                {
                    m_count = await m_reader.ReadAsync(m_buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
                    m_position = 0;
                    if (m_count == 0)
                        return m_line.Length > 0 ? m_line.ToString() : null;
                }

                var next = m_buffer[m_position++];

                // A line feed right after a carriage return ends nothing: the two are one end.
                if (m_isAfterReturn)
                {
                    m_isAfterReturn = false;
                    if (next == '\n')
                        continue;
                }

                if (next is '\n' or '\r')
                {
                    m_isAfterReturn = next == '\r';
                    return m_line.ToString();
                }

                if (m_line.Length >= m_maximumLength)
                    throw new InvalidDataException("a line of the stream is longer than its bound");

                m_line.Append(next);
            }
        }

        #endregion
    }
}
