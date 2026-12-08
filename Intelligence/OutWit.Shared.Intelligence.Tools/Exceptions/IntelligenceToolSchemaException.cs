using System;

namespace OutWit.Shared.Intelligence.Tools.Exceptions
{
    /// <summary>
    /// A tool's schema that cannot be held: not JSON, or using what the validator does not check. Thrown when the tool
    /// is defined or registered, never when it is called.
    /// </summary>
    public sealed class IntelligenceToolSchemaException : Exception
    {
        #region Constructors

        /// <summary>
        /// Creates the exception.
        /// </summary>
        /// <param name="message">What is wrong with the schema.</param>
        /// <param name="inner">The parser's failure, when the schema is not JSON.</param>
        public IntelligenceToolSchemaException(string message, Exception? inner = null)
            : base(message, inner)
        {
        }

        #endregion
    }
}
