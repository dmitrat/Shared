using System.Text.RegularExpressions;

namespace OutWit.Shared.Intelligence.Tools.Utils
{
    /// <summary>
    /// The rules of a tool's name: what model vendors and MCP clients accept alike.
    /// </summary>
    public static partial class IntelligenceToolName
    {
        #region Constants

        /// <summary>
        /// The longest a tool name may be.
        /// </summary>
        public const int MAXIMUM_LENGTH = 64;

        #endregion

        #region Functions

        /// <summary>
        /// Whether a name is a tool name: 1 to 64 of ASCII letters, digits, <c>_</c> and <c>-</c>.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <returns>True when it is.</returns>
        public static bool IsValid(string? name)
        {
            return !string.IsNullOrEmpty(name) && NamePattern().IsMatch(name);
        }

        // \z, not $: a name with a line break after it is no name.
        [GeneratedRegex(@"^[a-zA-Z0-9_-]{1,64}\z")]
        private static partial Regex NamePattern();

        #endregion
    }
}
