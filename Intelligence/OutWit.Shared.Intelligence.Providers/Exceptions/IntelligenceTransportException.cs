using System;
using OutWit.Shared.Intelligence.Providers.Model;

namespace OutWit.Shared.Intelligence.Providers.Exceptions
{
    /// <summary>
    /// A request that reached no answer, described without vendor text or credentials.
    /// </summary>
    public sealed class IntelligenceTransportException : Exception
    {
        #region Constructors

        /// <summary>
        /// Creates a safe, categorical failure.
        /// </summary>
        /// <param name="label">The request's label, or null.</param>
        /// <param name="code">The failure category.</param>
        /// <param name="statusCode">The service's HTTP status, when it answered with one.</param>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="code"/> is undefined.</exception>
        public IntelligenceTransportException(string? label, IntelligenceTransportErrorCode code, int? statusCode = null)
            : base("The model service did not complete the request.")
        {
            if (!Enum.IsDefined(typeof(IntelligenceTransportErrorCode), code))
                throw new ArgumentOutOfRangeException(nameof(code));
            Label = label;
            Code = code;
            StatusCode = statusCode;
        }

        #endregion

        #region Properties

        /// <summary>
        /// The label of the request that failed.
        /// </summary>
        public string? Label { get; }

        /// <summary>
        /// The failure category.
        /// </summary>
        public IntelligenceTransportErrorCode Code { get; }

        /// <summary>
        /// The service's HTTP status, if any.
        /// </summary>
        public int? StatusCode { get; }

        #endregion
    }
}
