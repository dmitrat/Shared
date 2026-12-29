using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;

namespace OutWit.Shared.Intelligence.Mcp
{
    /// <summary>
    /// The protocol's messages as they go over a stream: one to a line.
    /// </summary>
    internal sealed class IntelligenceMcpLines
    {
        #region Constants

        private const int BUFFER = 64 * 1024;

        private const byte END = (byte)'\n';

        #endregion

        #region Fields

        private readonly Stream m_stream;

        private byte[] m_buffer = new byte[BUFFER];

        private int m_begin;

        private int m_end;

        #endregion

        #region Constructors

        public IntelligenceMcpLines(Stream stream)
        {
            m_stream = stream;
        }

        #endregion

        #region Functions

        /// <summary>
        /// The next line that says something.
        /// </summary>
        /// <param name="cancellationToken">Cancels the reading.</param>
        /// <returns>The line with its end, whether or not the last one had it; null when no more comes.</returns>
        public async Task<byte[]?> ReadAsync(CancellationToken cancellationToken)
        {
            var seen = 0;
            while (true)
            {
                var found = m_buffer.AsSpan(m_begin + seen, m_end - m_begin - seen).IndexOf(END);
                if (found >= 0)
                {
                    var line = Take(seen + found + 1);
                    seen = 0;
                    if (!IsBlank(line))
                        return line;

                    continue;
                }

                seen = m_end - m_begin;
                MakeRoom();
                var count = await m_stream.ReadAsync(m_buffer.AsMemory(m_end), cancellationToken).ConfigureAwait(false);
                if (count > 0)
                {
                    m_end += count;
                    continue;
                }

                var last = Take(seen);
                return IsBlank(last) ? null : [.. last, END];
            }
        }

        /// <summary>
        /// The message a line holds.
        /// </summary>
        /// <param name="line">The line.</param>
        /// <returns>The message; null for what is none.</returns>
        public static JsonRpcMessage? Parse(byte[] line)
        {
            try
            {
                return JsonSerializer.Deserialize(line, McpJsonUtilities.DefaultOptions.GetTypeInfo(typeof(JsonRpcMessage))) as JsonRpcMessage;
            }
            catch (JsonException)
            {
                return null;
            }
        }

        /// <summary>
        /// A message as a line.
        /// </summary>
        /// <param name="message">The message.</param>
        /// <returns>The line with its end.</returns>
        public static byte[] Write(JsonRpcMessage message)
        {
            return [.. JsonSerializer.SerializeToUtf8Bytes(message, McpJsonUtilities.DefaultOptions.GetTypeInfo(typeof(JsonRpcMessage))), END];
        }

        #endregion

        #region Tools

        private byte[] Take(int count)
        {
            var line = m_buffer.AsSpan(m_begin, count).ToArray();
            m_begin += count;
            return line;
        }

        private void MakeRoom()
        {
            if (m_begin > 0)
            {
                m_buffer.AsSpan(m_begin, m_end - m_begin).CopyTo(m_buffer);
                (m_begin, m_end) = (0, m_end - m_begin);
            }

            if (m_end == m_buffer.Length)
                Array.Resize(ref m_buffer, m_buffer.Length * 2);
        }

        private static bool IsBlank(byte[] line)
        {
            return line.AsSpan().TrimStart(" \t\r\n"u8).IsEmpty;
        }

        #endregion
    }
}
