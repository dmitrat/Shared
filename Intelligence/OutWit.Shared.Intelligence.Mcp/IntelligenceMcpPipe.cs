using System;
using System.IO.Pipes;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace OutWit.Shared.Intelligence.Mcp
{
    /// <summary>
    /// What the two ends of the pipe agree on: its name and who may open it.
    /// </summary>
    internal static class IntelligenceMcpPipe
    {
        #region Constants

        /// <summary>Only the user the program runs as opens the pipe, and only their pipe is spoken to.</summary>
        public const PipeOptions OPTIONS = PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly;

        // On macOS the pipe is a file whose whole path has about a hundred characters.
        private const int LONGEST_PROGRAM = 20;

        private const int DIGITS = 12;

        #endregion

        #region Functions

        /// <summary>
        /// The pipe of a program: one for each user of the computer, since the names are common to all of them.
        /// </summary>
        /// <param name="program">The program, as both ends name it.</param>
        /// <returns>The name.</returns>
        public static string NameOf(string program)
        {
            var words = new string(program.Where(char.IsAsciiLetterOrDigit).Take(LONGEST_PROGRAM).ToArray()).ToLowerInvariant();
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{program}\n{Environment.UserDomainName}\n{Environment.UserName}"));
            return $"{words}-mcp-{Convert.ToHexString(hash)[..DIGITS].ToLowerInvariant()}";
        }

        #endregion
    }
}
