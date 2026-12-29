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

        /// <summary>
        /// Creates a safe, categorical failure with what the service said of it.
        /// </summary>
        /// <param name="label">The request's label, or null.</param>
        /// <param name="code">The failure category.</param>
        /// <param name="statusCode">The service's HTTP status, when it answered with one.</param>
        /// <param name="retryAfter">How long the service asked to wait, when it did.</param>
        /// <param name="isContextFull">Whether the request was refused for being longer than the model's context.</param>
        /// <param name="isModelMissing">Whether the service does not have the model.</param>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="code"/> is undefined.</exception>
        public IntelligenceTransportException(string? label, IntelligenceTransportErrorCode code, int? statusCode, TimeSpan? retryAfter, bool isContextFull, bool isModelMissing = false)
            : this(label, code, statusCode)
        {
            RetryAfter = retryAfter;
            IsContextFull = isContextFull;
            IsModelMissing = isModelMissing;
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

        /// <summary>
        /// How long the service asked to wait before another request; null when it did not say.
        /// </summary>
        public TimeSpan? RetryAfter { get; }

        /// <summary>
        /// Whether the service refused the request for being longer than the model's context.
        /// </summary>
        public bool IsContextFull { get; }

        /// <summary>
        /// Whether the service does not have the model: a name it does not know, or one its server has not installed.
        /// </summary>
        public bool IsModelMissing { get; }

        /// <summary>
        /// The service's own code of its refusal, a word of its protocol (<c>unsupported_value</c>); null when it gave none.
        /// </summary>
        public string? ServiceCode { get; init; }

        /// <summary>
        /// The parameter of the request the service named in its refusal (<c>reasoning.effort</c>); null when it named none.
        /// </summary>
        public string? ServiceParameter { get; init; }

        #endregion
    }
}
