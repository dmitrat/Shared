using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using Anthropic.Exceptions;
using Microsoft.Extensions.Logging;
using OutWit.Shared.Intelligence.Providers.Exceptions;
using OutWit.Shared.Intelligence.Providers.Model;

namespace OutWit.Shared.Intelligence.Provider.Anthropic
{
    /// <summary>
    /// The SDK's exceptions as this boundary's failures. A vendor's error can echo a request's content, so only its status
    /// and its category leave: the words are read here once, to tell the one refusal the provider answers itself.
    /// </summary>
    internal static class FailureAnthropic
    {
        #region Constants

        // The part of the refusal its documentation promises to keep.
        private const string BOUND = "bound to a different conversation";

        // The refusal of a request longer than the model's context has no code of its own, and its documentation does not
        // give its words: these are the ones it is known by, and another wording is a refusal like any other.
        private const string TOO_LONG = "prompt is too long";

        private const string NOT_FOUND = "not_found_error";

        // Every refusal of a summary names the block's type, or its member.
        private const string COMPACTION = "compaction";

        #endregion

        #region Functions

        /// <summary>
        /// The failure of this boundary an exception of the SDK is.
        /// </summary>
        /// <param name="logger">Where the status and the duration go.</param>
        /// <param name="label">The request's label.</param>
        /// <param name="exception">The exception.</param>
        /// <param name="started">When the request was sent.</param>
        /// <param name="retryAfter">How long the service's last answer asked to wait; null when it did not.</param>
        /// <param name="cancellationToken">The caller's: telling a timeout from a cancellation.</param>
        /// <returns>The failure; null for an exception that is not the SDK's, a cancellation the caller asked for included.</returns>
        public static Exception? Of(ILogger logger, string? label, Exception exception, DateTimeOffset started, TimeSpan? retryAfter,
            CancellationToken cancellationToken)
        {
            var duration = (DateTimeOffset.UtcNow - started).TotalMilliseconds;
            switch (exception)
            {
                case AnthropicApiException api:
                    var status = (int)api.StatusCode;
                    logger.LogInformation("Claude HTTP response: status {StatusCode} after {DurationMs} ms", status, duration);
                    return new IntelligenceTransportException(label, Classify(status), status, retryAfter, IsTooLong(api), IsModelMissing(api));

                case AnthropicSseException sse:
                    // An error said inside a stream: its kind is known, its words are not passed on.
                    logger.LogInformation("Claude stream reported an error after {DurationMs} ms", duration);
                    return new IntelligenceTransportException(label, ClassifyStreamed(sse.Type?.Raw()));

                case AnthropicIOException or IOException or HttpRequestException:
                    return new IntelligenceTransportException(label, IntelligenceTransportErrorCode.Network);

                case OperationCanceledException when !cancellationToken.IsCancellationRequested:
                    // The SDK reports its own request timeout as a cancellation the caller did not ask for.
                    logger.LogInformation("Claude request timed out after {DurationMs} ms", duration);
                    return new IntelligenceTransportException(label, IntelligenceTransportErrorCode.Timeout);

                case AnthropicInvalidDataException or JsonException:
                    return new IntelligenceEnvelopeException(label);

                default:
                    return null;
            }
        }

        /// <summary>
        /// Whether the service refused a request for the thinking in it: thinking is taken back only after what it first
        /// came after, and something before it (the instructions, the tools, a message) is not what it was.
        /// </summary>
        /// <param name="exception">The SDK's exception.</param>
        /// <returns>True for that refusal alone.</returns>
        public static bool IsThinkingRefused(Exception exception)
        {
            return exception is AnthropicApiException { StatusCode: HttpStatusCode.BadRequest } api &&
                   api.ResponseBody?.Contains(BOUND, StringComparison.OrdinalIgnoreCase) == true;
        }

        /// <summary>
        /// Whether the service refused a request for the summary in it: one it did not sign, or takes back no more.
        /// </summary>
        /// <param name="exception">The SDK's exception.</param>
        /// <returns>True when the refusal is about a summary.</returns>
        public static bool IsSummaryRefused(Exception exception)
        {
            return exception is AnthropicApiException { StatusCode: HttpStatusCode.BadRequest } api &&
                   api.ResponseBody?.Contains(COMPACTION, StringComparison.OrdinalIgnoreCase) == true;
        }

        // The request does not fit: the model's context, or the most bytes the service takes.
        private static bool IsTooLong(AnthropicApiException api)
        {
            return api.StatusCode == HttpStatusCode.RequestEntityTooLarge ||
                   api.StatusCode == HttpStatusCode.BadRequest && api.ResponseBody?.Contains(TOO_LONG, StringComparison.OrdinalIgnoreCase) == true;
        }

        // The one thing a request for an answer names is its model; an address with nothing behind it answers otherwise.
        private static bool IsModelMissing(AnthropicApiException api)
        {
            return api.StatusCode == HttpStatusCode.NotFound && api.ResponseBody?.Contains(NOT_FOUND, StringComparison.Ordinal) == true;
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

        // The kind of an error a stream said, from its type.
        private static IntelligenceTransportErrorCode ClassifyStreamed(string? type)
        {
            return type switch
            {
                "authentication_error" or "permission_error" or "billing_error" => IntelligenceTransportErrorCode.AccessDenied,
                "rate_limit_error" => IntelligenceTransportErrorCode.Throttled,
                "timeout_error" => IntelligenceTransportErrorCode.Timeout,
                "invalid_request_error" or "not_found_error" => IntelligenceTransportErrorCode.Rejected,
                _ => IntelligenceTransportErrorCode.Unavailable
            };
        }

        #endregion
    }
}
