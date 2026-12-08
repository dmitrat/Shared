using System.Linq;

namespace OutWit.Shared.Intelligence.Providers.Utils
{
    /// <summary>
    /// What a model name may be before it is sent.
    /// </summary>
    public static class IntelligenceModelId
    {
        #region Constants

        /// <summary>
        /// The longest model name sent.
        /// </summary>
        public const int MAXIMUM_LENGTH = 200;

        #endregion

        #region Functions

        /// <summary>
        /// Whether a model name is one bounded token without whitespace or control characters.
        /// </summary>
        /// <param name="value">The model name.</param>
        /// <returns>Whether it can be sent.</returns>
        public static bool IsValid(string? value)
        {
            var trimmed = value?.Trim() ?? string.Empty;
            return trimmed.Length > 0 && trimmed.Length <= MAXIMUM_LENGTH &&
                   !trimmed.Any(character => char.IsWhiteSpace(character) || char.IsControl(character));
        }

        #endregion
    }
}
