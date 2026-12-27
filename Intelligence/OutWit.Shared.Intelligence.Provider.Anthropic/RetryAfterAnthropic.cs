using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace OutWit.Shared.Intelligence.Provider.Anthropic
{
    /// <summary>
    /// The way of the SDK's requests to the caller's HTTP client, kept to read how long the service asks to wait: the SDK
    /// heeds that header in its own retries and leaves it out of the exception it throws after them. One of these serves
    /// one call of the provider.
    /// </summary>
    internal sealed class RetryAfterAnthropic : HttpMessageHandler
    {
        #region Fields

        private readonly HttpClient m_client;

        #endregion

        #region Constructors

        public RetryAfterAnthropic(HttpClient client)
        {
            m_client = client;
        }

        #endregion

        #region Functions

        /// <summary>
        /// An HTTP client over the caller's: its own timeout is none, the SDK's and the caller's hold.
        /// </summary>
        public HttpClient Client()
        {
            return new HttpClient(this, disposeHandler: false) { Timeout = Timeout.InfiniteTimeSpan };
        }

        /// <inheritdoc />
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            // An HTTP client takes a request message once: the caller's gets its own, of the same content.
            var passed = new HttpRequestMessage(request.Method, request.RequestUri) { Content = request.Content, Version = request.Version, VersionPolicy = request.VersionPolicy };
            foreach (var header in request.Headers)
                passed.Headers.TryAddWithoutValidation(header.Key, header.Value);

            var response = await m_client.SendAsync(passed, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            var asked = response.Headers.RetryAfter;
            var wait = asked?.Delta ?? (asked?.Date is { } date ? date - DateTimeOffset.UtcNow : null);
            Said = wait > TimeSpan.Zero ? wait : null;
            return response;
        }

        #endregion

        #region Properties

        /// <summary>
        /// How long the service's last answer asked to wait; null when it did not.
        /// </summary>
        public TimeSpan? Said { get; private set; }

        #endregion
    }
}
