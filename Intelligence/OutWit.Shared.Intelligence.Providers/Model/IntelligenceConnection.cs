using System;
using OutWit.Common.Abstract;
using OutWit.Common.Values;
using OutWit.Shared.Intelligence.Providers.Interfaces;
using OutWit.Shared.Intelligence.Providers.Utils;

namespace OutWit.Shared.Intelligence.Providers.Model
{
    /// <summary>
    /// Where and how a provider talks to its service. It holds no key: keys come from an
    /// <see cref="IIntelligenceKeySource"/>, once a request. Every value has a default, so a connection needs only a
    /// model to be used.
    /// </summary>
    public sealed class IntelligenceConnection : ModelBase
    {
        #region Constants

        /// <summary>
        /// The most automatic retries a connection may ask for.
        /// </summary>
        public const int MAXIMUM_RETRIES = 10;

        /// <summary>
        /// The default number of automatic retries.
        /// </summary>
        public const int DEFAULT_RETRIES = 2;

        /// <summary>
        /// The default time one request may take.
        /// </summary>
        public static readonly TimeSpan DEFAULT_REQUEST_TIMEOUT = TimeSpan.FromSeconds(90);

        #endregion

        #region Functions

        /// <summary>
        /// Why the connection cannot be used, or null when it can: a model that is not one bounded token, retries out
        /// of range, a timeout that is not positive, or a base URL that is not an absolute http or https address.
        /// </summary>
        /// <returns>The reason, in one line, or null.</returns>
        public string? Problem()
        {
            if (!IntelligenceModelId.IsValid(ModelId))
                return "The model name is missing or malformed.";

            return ServiceProblem();
        }

        /// <summary>
        /// Why the connection's service cannot be asked, whatever the model: what a connection must hold to list its
        /// models, before one is chosen.
        /// </summary>
        /// <returns>The reason, in one line, or null.</returns>
        public string? ServiceProblem()
        {
            if (MaximumRetries < 0 || MaximumRetries > MAXIMUM_RETRIES)
                return $"Retries must be between 0 and {MAXIMUM_RETRIES}.";
            if (RequestTimeout <= TimeSpan.Zero)
                return "The request timeout must be positive.";
            if (BaseUrl is not null && (!Uri.TryCreate(BaseUrl, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)))
                return "The base URL must be an absolute http or https address.";
            return null;
        }

        #endregion

        #region ModelBase

        /// <inheritdoc />
        public override bool Is(ModelBase modelBase, double tolerance = DEFAULT_TOLERANCE)
        {
            return modelBase is IntelligenceConnection other &&
                   string.Equals(BaseUrl, other.BaseUrl, StringComparison.Ordinal) &&
                   string.Equals(ModelId, other.ModelId, StringComparison.Ordinal) &&
                   MaximumRetries.Is(other.MaximumRetries) && RequestTimeout.Equals(other.RequestTimeout) && IsPromptCached == other.IsPromptCached;
        }

        /// <inheritdoc />
        public override IntelligenceConnection Clone()
        {
            return new IntelligenceConnection { BaseUrl = BaseUrl, ModelId = ModelId, MaximumRetries = MaximumRetries, RequestTimeout = RequestTimeout, IsPromptCached = IsPromptCached };
        }

        #endregion

        #region Properties

        /// <summary>
        /// The service's base URL, or null for the vendor's own (<see cref="IIntelligenceProviderFactory.DefaultBaseUrl"/>).
        /// </summary>
        public string? BaseUrl { get; set; }

        /// <summary>
        /// The model a request is sent to when it does not choose another.
        /// </summary>
        public string ModelId { get; set; } = string.Empty;

        /// <summary>
        /// Automatic retries of a throttled, overloaded or interrupted request.
        /// </summary>
        public int MaximumRetries { get; set; } = DEFAULT_RETRIES;

        /// <summary>
        /// How long one attempt may take.
        /// </summary>
        public TimeSpan RequestTimeout { get; set; } = DEFAULT_REQUEST_TIMEOUT;

        /// <summary>
        /// Whether a conversation asks its service to keep what a next request begins with (the tools, the instructions, the
        /// messages so far), where the service wants to be asked: read again it costs a small part of its price, and keeping
        /// it a little more than its price. A service that does so by itself, or not at all, is not told.
        /// </summary>
        public bool IsPromptCached { get; set; } = true;

        #endregion
    }
}
