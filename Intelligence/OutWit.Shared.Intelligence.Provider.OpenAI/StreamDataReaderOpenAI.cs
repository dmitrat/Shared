using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using OutWit.Shared.Intelligence.Http;
using OutWit.Shared.Intelligence.Providers.Model;

namespace OutWit.Shared.Intelligence.Provider.OpenAI
{
    /// <summary>
    /// Reads the data of server-sent events, as both of the protocol's streams come: a stream silent for too long, broken
    /// off, or over its bound is said once, and is the last thing said. A stream the service closed just ends.
    /// </summary>
    internal static class StreamDataReaderOpenAI
    {
        #region Constants

        private const string DATA = "data:";

        private const int MAXIMUM_LINE = 4 * 1024 * 1024;

        #endregion

        #region Functions

        /// <summary>
        /// The events' data, in order.
        /// </summary>
        /// <param name="stream">The answer's body.</param>
        /// <param name="idle">Cancelled when no line comes in time: reset after each line.</param>
        /// <param name="idleTime">How long a stream may be silent.</param>
        /// <param name="maximumBytes">The bound on the whole stream.</param>
        /// <param name="cancellationToken">The caller's: a cancelled stream throws.</param>
        public static async IAsyncEnumerable<StreamDataOpenAI> ReadAsync(Stream stream, CancellationTokenSource idle, TimeSpan idleTime, int maximumBytes,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var lines = new HttpLines(reader, MAXIMUM_LINE);
            long read = 0;
            while (true)
            {
                string? line = null;
                StreamDataOpenAI? broken = null;
                try
                {
                    idle.CancelAfter(idleTime);
                    line = await lines.ReadLineAsync(idle.Token).ConfigureAwait(false);

                    // The time the caller takes with an event is not the stream's silence.
                    idle.CancelAfter(Timeout.InfiniteTimeSpan);
                }
                catch (InvalidDataException)
                {
                    // A line over its bound is refused before it is held whole.
                    broken = new StreamDataOpenAI(string.Empty, IsUnreadable: true);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    broken = new StreamDataOpenAI(string.Empty, IntelligenceTransportErrorCode.Timeout);
                }
                catch (IOException)
                {
                    broken = new StreamDataOpenAI(string.Empty, IntelligenceTransportErrorCode.Network);
                }

                // The bound is on what came over the wire: the line's bytes and its end.
                if (line is not null && (read += Encoding.UTF8.GetByteCount(line) + 1) > maximumBytes)
                    broken = new StreamDataOpenAI(string.Empty, IsUnreadable: true);

                if (broken is { } last)
                {
                    yield return last;
                    yield break;
                }

                if (line is null)
                    yield break;

                if (line.StartsWith(DATA, StringComparison.Ordinal))
                    yield return new StreamDataOpenAI(line.Substring(DATA.Length).Trim());
            }
        }

        #endregion
    }
}
