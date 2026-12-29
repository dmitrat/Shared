using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using OutWit.Shared.Intelligence.Providers.Exceptions;
using OutWit.Shared.Intelligence.Providers.Interfaces;
using OutWit.Shared.Intelligence.Providers.Model;

namespace OutWit.Shared.Intelligence.Http
{
    /// <summary>
    /// The HTTP of one connection: a request posted with the key read once, retried on a refused connection and on
    /// 408, 409, 429 and 5xx (honouring the service's Retry-After, never past 30 seconds), its answer read within a
    /// bound. A stream is retried only before its answer began: an answer once begun is never asked again. Vendor
    /// error bodies never leave it: a failure carries a category, the status, the error's code and parameter, and what a
    /// provider told from its beginning (<see cref="RefusalOf"/>). The source is shared by the providers over plain HTTP, compiled into each.
    /// </summary>
    internal abstract class HttpTransport
    {
        #region Constants

        private const string JSON = "application/json";

        /// <summary>The longest wait a service's Retry-After may ask for before a retry.</summary>
        public static readonly TimeSpan MAXIMUM_RETRY_AFTER = TimeSpan.FromSeconds(30);

        private const int MAXIMUM_ERROR_BYTES = 64 * 1024;

        #endregion

        #region Fields

        private readonly IntelligenceConnection m_connection;
        private readonly IIntelligenceKeySource m_keys;
        private readonly HttpClient m_client;
        private readonly ILogger m_logger;
        private readonly Func<TimeSpan, CancellationToken, Task> m_delay;
        private readonly int m_maximumResponseBytes;

        #endregion

        #region Constructors

        protected HttpTransport(IntelligenceConnection connection, IIntelligenceKeySource keys, HttpClient client, ILogger logger,
            Func<TimeSpan, CancellationToken, Task> delay, int maximumResponseBytes)
        {
            m_connection = connection;
            m_keys = keys;
            m_client = client;
            m_logger = logger;
            m_delay = delay;
            m_maximumResponseBytes = maximumResponseBytes;
        }

        #endregion

        #region Functions

        /// <summary>
        /// Posts a request and reads its answer whole.
        /// </summary>
        /// <param name="label">The request's label.</param>
        /// <param name="url">The address.</param>
        /// <param name="body">The request, as JSON.</param>
        /// <param name="cancellationToken">Cancels the request.</param>
        /// <param name="more">Time beyond the connection's for the answer to come; zero for none.</param>
        public Task<string> PostAsync(string? label, string url, string body, CancellationToken cancellationToken, TimeSpan more = default)
        {
            return AskAsync(label, url, body, more, cancellationToken);
        }

        /// <summary>
        /// Gets an answer and reads it whole.
        /// </summary>
        public Task<string> GetAsync(string? label, string url, CancellationToken cancellationToken)
        {
            return AskAsync(label, url, null, default, cancellationToken);
        }

        private async Task<string> AskAsync(string? label, string url, string? body, TimeSpan more, CancellationToken cancellationToken)
        {
            using var answer = await SendAsync(label, url, body, more, cancellationToken).ConfigureAwait(false);
            try
            {
                return await ReadBoundedAsync(answer.Response.Content, answer.Timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new IntelligenceTransportException(label, IntelligenceTransportErrorCode.Timeout);
            }
            catch (Exception exception) when (exception is HttpRequestException or IOException)
            {
                // A body that broke off after its headers is a dropped connection too.
                throw new IntelligenceTransportException(label, IntelligenceTransportErrorCode.Network);
            }
        }

        /// <summary>
        /// Posts a request whose answer is a stream, and gives the answer once it began, with its attempt's timeout: the
        /// caller reads and disposes it.
        /// </summary>
        /// <param name="label">The request's label.</param>
        /// <param name="url">The address.</param>
        /// <param name="body">The request, as JSON.</param>
        /// <param name="cancellationToken">Cancels the request.</param>
        /// <param name="more">Time beyond the connection's for the answer to begin; zero for none.</param>
        public Task<HttpAnswer> OpenStreamAsync(string? label, string url, string body, CancellationToken cancellationToken, TimeSpan more = default)
        {
            return SendAsync(label, url, body, more, cancellationToken);
        }

        /// <summary>
        /// The bound on an answer's bytes.
        /// </summary>
        public int MaximumResponseBytes => m_maximumResponseBytes;

        /// <summary>
        /// The longest a request waits for its answer to begin, and a stream between two of its lines.
        /// </summary>
        public TimeSpan RequestTimeout => m_connection.RequestTimeout;

        private async Task<HttpAnswer> SendAsync(string? label, string url, string? body, TimeSpan more, CancellationToken cancellationToken)
        {
            var key = await m_keys.GetKeyAsync(cancellationToken).ConfigureAwait(false);
            if (key is not null && key.Any(char.IsControl))
            {
                m_logger.LogWarning("The service's key is malformed; no request was sent");
                throw new IntelligenceTransportException(label, IntelligenceTransportErrorCode.NotConfigured);
            }

            for (var attempt = 0; ; attempt++)
            {
                var started = DateTimeOffset.UtcNow;
                var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(m_connection.RequestTimeout + more);
                using var message = new HttpRequestMessage(body is null ? HttpMethod.Get : HttpMethod.Post, url);
                if (body is not null)
                    message.Content = new StringContent(body, Encoding.UTF8, JSON);
                if (!string.IsNullOrWhiteSpace(key))
                    message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key.Trim());

                HttpResponseMessage response;
                try
                {
                    response = await m_client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
                }
                catch (Exception) when (Dispose(timeout))
                {
                    throw;
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    m_logger.LogInformation("The service timed out after {DurationMs} ms", (DateTimeOffset.UtcNow - started).TotalMilliseconds);
                    throw new IntelligenceTransportException(label, IntelligenceTransportErrorCode.Timeout);
                }
                catch (HttpRequestException)
                {
                    if (attempt < m_connection.MaximumRetries)
                    {
                        await m_delay(Backoff(attempt), cancellationToken).ConfigureAwait(false);
                        continue;
                    }

                    throw new IntelligenceTransportException(label, IntelligenceTransportErrorCode.Network);
                }

                var status = (int)response.StatusCode;
                m_logger.LogInformation("The service answered: status {StatusCode} after {DurationMs} ms", status, (DateTimeOffset.UtcNow - started).TotalMilliseconds);
                if (response.IsSuccessStatusCode)
                    return new HttpAnswer(response, timeout);

                using (timeout)
                using (response)
                {
                    // Vendor error bodies can echo request content; only the status leaves this boundary, the words of the
                    // protocol (HttpServiceError), and what kind of refusal it is.
                    if (IsTransient(status) && attempt < m_connection.MaximumRetries)
                    {
                        await m_delay(Shorter(RetryAfter(response), MAXIMUM_RETRY_AFTER) ?? Backoff(attempt), cancellationToken).ConfigureAwait(false);
                        continue;
                    }

                    var (refusal, error) = await RefusalAsync(response, timeout.Token).ConfigureAwait(false);
                    if (error.Code is not null || error.Parameter is not null)
                        m_logger.LogInformation("The service refused the request: {Category}, code {ServiceCode}, parameter {ServiceParameter}", Classify(status), error.Code, error.Parameter);

                    throw new IntelligenceTransportException(label, Classify(status), status, RetryAfter(response),
                        refusal == HttpRefusal.ContextFull, refusal == HttpRefusal.ModelMissing) { ServiceCode = error.Code, ServiceParameter = error.Parameter };
                }
            }
        }

        // Disposes an attempt's timeout on the way out of a failed send, and lets the failure be handled as it is.
        private static bool Dispose(CancellationTokenSource timeout)
        {
            timeout.Dispose();
            return false;
        }

        private async Task<string> ReadBoundedAsync(HttpContent content, CancellationToken cancellationToken)
        {
            using var stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var buffer = new MemoryStream();
            var chunk = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(chunk, 0, chunk.Length, cancellationToken).ConfigureAwait(false)) > 0)
            {
                if (buffer.Length + read > m_maximumResponseBytes)
                    throw new IntelligenceEnvelopeException(null);

                buffer.Write(chunk, 0, read);
            }

            return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
        }

        /// <summary>
        /// What kind of refusal a service's error is, told from its status and its beginning, which stay here.
        /// </summary>
        /// <param name="status">The status: bad request or not found.</param>
        /// <param name="error">The error's beginning, as it came.</param>
        /// <returns>The kind; <see cref="HttpRefusal.Other"/> when it says nothing more.</returns>
        protected abstract HttpRefusal RefusalOf(HttpStatusCode status, string error);

        // An error that cannot be read says nothing more; a service that is down is not asked what it says.
        private async Task<(HttpRefusal Refusal, HttpServiceError Error)> RefusalAsync(HttpResponseMessage response, CancellationToken cancellationToken)
        {
            var isTooLarge = response.StatusCode == HttpStatusCode.RequestEntityTooLarge;
            if ((int)response.StatusCode >= 500)
                return (HttpRefusal.Other, HttpServiceError.NONE);

            try
            {
                using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                var beginning = new byte[MAXIMUM_ERROR_BYTES];
                var length = 0;
                int read;
                while (length < beginning.Length && (read = await stream.ReadAsync(beginning, length, beginning.Length - length, cancellationToken).ConfigureAwait(false)) > 0)
                    length += read;

                var error = Encoding.UTF8.GetString(beginning, 0, length);
                var refusal = isTooLarge ? HttpRefusal.ContextFull
                    : response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.NotFound ? RefusalOf(response.StatusCode, error)
                    : HttpRefusal.Other;
                return (refusal, HttpServiceError.Read(error));
            }
            catch (Exception exception) when (exception is HttpRequestException or IOException or OperationCanceledException)
            {
                return (isTooLarge ? HttpRefusal.ContextFull : HttpRefusal.Other, HttpServiceError.NONE);
            }
        }

        // The service's wait, said as seconds or as a date; one already past is none.
        private static TimeSpan? RetryAfter(HttpResponseMessage response)
        {
            var header = response.Headers.RetryAfter;
            var wait = header?.Delta ?? (header?.Date is { } date ? date - DateTimeOffset.UtcNow : null);
            if (wait is null)
                return null;

            return wait.Value < TimeSpan.Zero ? null : wait;
        }

        private static TimeSpan? Shorter(TimeSpan? wait, TimeSpan longest)
        {
            return wait > longest ? longest : wait;
        }

        private static TimeSpan Backoff(int attempt)
        {
            return TimeSpan.FromMilliseconds(Math.Min(500 * Math.Pow(2, attempt), 8000));
        }

        private static bool IsTransient(int status)
        {
            return status is 408 or 409 or 429 || status >= 500;
        }

        private static IntelligenceTransportErrorCode Classify(int status)
        {
            return status switch
            {
                401 or 403 => IntelligenceTransportErrorCode.AccessDenied,
                408 => IntelligenceTransportErrorCode.Timeout,
                429 => IntelligenceTransportErrorCode.Throttled,
                >= 500 => IntelligenceTransportErrorCode.Unavailable,
                _ => IntelligenceTransportErrorCode.Rejected
            };
        }

        #endregion
    }
}
