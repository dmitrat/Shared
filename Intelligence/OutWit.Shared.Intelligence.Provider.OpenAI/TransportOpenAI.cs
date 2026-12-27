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

namespace OutWit.Shared.Intelligence.Provider.OpenAI
{
    /// <summary>
    /// The HTTP of one connection: a request posted with the key read once, retried on a refused connection and on
    /// 408, 409, 429 and 5xx (honouring the service's Retry-After, never past 30 seconds), its answer read within a
    /// bound. A stream is retried only before its answer began: an answer once begun is never asked again. Vendor
    /// error bodies never leave it: a failure carries a category and the status.
    /// </summary>
    internal sealed class TransportOpenAI
    {
        #region Constants

        private const string JSON = "application/json";

        // The codes and words a request longer than the model's context is refused with: OpenAI's own, llama.cpp's, and what
        // vLLM and the servers after it say. They are looked for in the error's beginning and go no further.
        private static readonly string[] TOO_LONG = ["context_length_exceeded", "exceed_context_size", "maximum context length"];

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

        public TransportOpenAI(IntelligenceConnection connection, IIntelligenceKeySource keys, HttpClient client, ILogger logger,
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
        public Task<string> PostAsync(string? label, string url, string body, CancellationToken cancellationToken)
        {
            return AskAsync(label, url, body, cancellationToken);
        }

        /// <summary>
        /// Gets an answer and reads it whole.
        /// </summary>
        public Task<string> GetAsync(string? label, string url, CancellationToken cancellationToken)
        {
            return AskAsync(label, url, null, cancellationToken);
        }

        private async Task<string> AskAsync(string? label, string url, string? body, CancellationToken cancellationToken)
        {
            using var answer = await SendAsync(label, url, body, cancellationToken).ConfigureAwait(false);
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
        public Task<AnswerOpenAI> OpenStreamAsync(string? label, string url, string body, CancellationToken cancellationToken)
        {
            return SendAsync(label, url, body, cancellationToken);
        }

        /// <summary>
        /// The bound on an answer's bytes.
        /// </summary>
        public int MaximumResponseBytes => m_maximumResponseBytes;

        /// <summary>
        /// The longest a request waits for its answer to begin, and a stream between two of its lines.
        /// </summary>
        public TimeSpan RequestTimeout => m_connection.RequestTimeout;

        private async Task<AnswerOpenAI> SendAsync(string? label, string url, string? body, CancellationToken cancellationToken)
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
                timeout.CancelAfter(m_connection.RequestTimeout);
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
                    return new AnswerOpenAI(response, timeout);

                using (timeout)
                using (response)
                {
                    // Vendor error bodies can echo request content; only the status leaves this boundary, and whether the
                    // request did not fit.
                    if (IsTransient(status) && attempt < m_connection.MaximumRetries)
                    {
                        await m_delay(Shorter(RetryAfter(response), IntelligenceProviderOpenAI.MAXIMUM_RETRY_AFTER) ?? Backoff(attempt), cancellationToken).ConfigureAwait(false);
                        continue;
                    }

                    throw new IntelligenceTransportException(label, Classify(status), status, RetryAfter(response),
                        await IsTooLongAsync(response, timeout.Token).ConfigureAwait(false));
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

        // Whether a request was refused for not fitting the model's context: told from the error's beginning, which stays
        // here. An error that cannot be read says nothing of it.
        private static async Task<bool> IsTooLongAsync(HttpResponseMessage response, CancellationToken cancellationToken)
        {
            if (response.StatusCode == HttpStatusCode.RequestEntityTooLarge)
                return true;

            if (response.StatusCode != HttpStatusCode.BadRequest)
                return false;

            try
            {
                using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                var beginning = new byte[MAXIMUM_ERROR_BYTES];
                var length = 0;
                int read;
                while (length < beginning.Length && (read = await stream.ReadAsync(beginning, length, beginning.Length - length, cancellationToken).ConfigureAwait(false)) > 0)
                    length += read;

                var text = Encoding.UTF8.GetString(beginning, 0, length);
                return TOO_LONG.Any(words => text.Contains(words, StringComparison.OrdinalIgnoreCase));
            }
            catch (Exception exception) when (exception is HttpRequestException or IOException or OperationCanceledException)
            {
                return false;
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
