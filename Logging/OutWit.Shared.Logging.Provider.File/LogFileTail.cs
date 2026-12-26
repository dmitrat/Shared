using System;
using System.IO;
using System.Threading;

namespace OutWit.Shared.Logging.Provider.File
{
    /// <summary>
    /// Finds where the last lines of a log file begin, reading the file from its end,
    /// so that the work depends on the lines asked for and not on the size of the file.
    /// </summary>
    internal static class LogFileTail
    {
        #region Constants

        private const int BLOCK_SIZE = 64 * 1024;

        private const byte LINE_FEED = (byte)'\n';

        #endregion

        #region Functions

        /// <summary>
        /// Returns the position of the first byte of the last <paramref name="lineCount"/> lines,
        /// or <c>0</c> when the file has no more lines than that.
        /// </summary>
        /// <param name="stream">A seekable stream over text in UTF-8, where a line feed is always one byte of its own.</param>
        /// <param name="lineCount">How many lines to keep, one or more.</param>
        /// <param name="cancellationToken">Stops the search between two blocks.</param>
        /// <returns>The position to read from.</returns>
        public static long FindStart(Stream stream, int lineCount, CancellationToken cancellationToken)
        {
            // The line feed at the very end closes the last line and begins no other.
            var end = stream.Length;
            var closing = end - 1;

            var block = new byte[BLOCK_SIZE];
            var found = 0;

            while (end > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var size = (int)Math.Min(BLOCK_SIZE, end);
                var start = end - size;
                stream.Position = start;
                stream.ReadExactly(block, 0, size);

                for (var i = size - 1; i >= 0; i--)
                {
                    if (block[i] != LINE_FEED || start + i == closing)
                        continue;

                    if (++found == lineCount)
                        return start + i + 1;
                }

                end = start;
            }

            return 0;
        }

        #endregion
    }
}
