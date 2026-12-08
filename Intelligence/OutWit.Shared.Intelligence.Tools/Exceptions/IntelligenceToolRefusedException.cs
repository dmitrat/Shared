using System;

namespace OutWit.Shared.Intelligence.Tools.Exceptions
{
    /// <summary>
    /// A tool's refusal of a call, thrown by its handler: the words go to the caller, who may correct the call; it is
    /// no fault of the program.
    /// </summary>
    public sealed class IntelligenceToolRefusedException : Exception
    {
        #region Constructors

        /// <summary>
        /// Creates the refusal.
        /// </summary>
        /// <param name="message">Why, for the caller.</param>
        /// <param name="code">A safe, stable code; null when the words say enough.</param>
        public IntelligenceToolRefusedException(string message, string? code = null)
            : base(message)
        {
            Code = code;
        }

        #endregion

        #region Properties

        /// <summary>
        /// A safe, stable code of the refusal; null when the words say enough.
        /// </summary>
        public string? Code { get; }

        #endregion
    }
}
