using System;
using System.Text.Json;
using OutWit.Shared.Intelligence.Http;
using OutWit.Shared.Intelligence.Providers.Exceptions;
using OutWit.Shared.Intelligence.Providers.Model;

namespace OutWit.Shared.Intelligence.Provider.OpenAI
{
    /// <summary>
    /// A failure the service says inside an answer that began well (HTTP 200): its kind, from its type and code. Its
    /// message is not read.
    /// </summary>
    internal static class FailureOpenAI
    {
        #region Constants

        /// <summary>The code of a request longer than the model's context.</summary>
        public const string CONTEXT_FULL = "context_length_exceeded";

        /// <summary>The code of a model the service does not have.</summary>
        public const string MODEL_NOT_FOUND = "model_not_found";

        // What the service answers the same request with when it is not streamed.
        private const int BAD_REQUEST = 400;

        #endregion

        #region Functions

        /// <summary>
        /// The kind of an error.
        /// </summary>
        /// <param name="error">The error's object.</param>
        public static IntelligenceTransportErrorCode KindOf(JsonElement error)
        {
            var kind = (ConversationWireOpenAI.String(error, "type") ?? string.Empty) + " " + (ConversationWireOpenAI.String(error, "code") ?? string.Empty);
            if (kind.Contains("rate_limit", StringComparison.Ordinal))
                return IntelligenceTransportErrorCode.Throttled;

            if (kind.Contains("server_error", StringComparison.Ordinal) || kind.Contains("overloaded", StringComparison.Ordinal))
                return IntelligenceTransportErrorCode.Unavailable;

            return IntelligenceTransportErrorCode.Rejected;
        }

        /// <summary>
        /// The refusal of a request whose answer had not begun: what a refusal by status would have been.
        /// </summary>
        /// <param name="label">The request's label.</param>
        /// <param name="error">The error's object.</param>
        public static IntelligenceTransportException Of(string? label, JsonElement error)
        {
            var kind = KindOf(error);
            var said = HttpServiceError.Of(error);
            return new IntelligenceTransportException(label, kind, kind == IntelligenceTransportErrorCode.Rejected ? BAD_REQUEST : null, null,
                said.Code == CONTEXT_FULL, said.Code == MODEL_NOT_FOUND) { ServiceCode = said.Code, ServiceParameter = said.Parameter };
        }

        #endregion
    }
}
