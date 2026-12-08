using System;

namespace OutWit.Shared.Intelligence.Providers.Exceptions
{
    /// <summary>
    /// The service answered, but its envelope could not be read (not the expected JSON, or too large). The service's
    /// text is never carried.
    /// </summary>
    public sealed class IntelligenceEnvelopeException : InvalidOperationException
    {
        #region Constructors

        /// <summary>
        /// Creates the failure.
        /// </summary>
        /// <param name="label">The request's label, or null.</param>
        public IntelligenceEnvelopeException(string? label)
            : base("The model service's answer could not be read.")
        {
            Label = label;
        }

        #endregion

        #region Properties

        /// <summary>
        /// The label of the request whose answer could not be read.
        /// </summary>
        public string? Label { get; }

        #endregion
    }
}
