using System;

namespace OutWit.Shared.Intelligence.Http
{
    /// <summary>
    /// Looks for a service's words in its error.
    /// </summary>
    internal static class HttpWords
    {
        #region Functions

        /// <summary>
        /// Whether a text has the words, whatever their case.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <param name="words">The words.</param>
        /// <returns>Whether it has them.</returns>
        public static bool ContainsWords(this string text, string words)
        {
            return text.Contains(words, StringComparison.OrdinalIgnoreCase);
        }

        #endregion
    }
}
