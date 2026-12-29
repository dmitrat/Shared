using System.Linq;
using System.Text.Json;

namespace OutWit.Shared.Intelligence.Http
{
    /// <summary>
    /// The words of the protocol in a service's error: its code and the parameter it names. The error's message is never
    /// read: it can hold the request's content. A value that does not look like a code or a parameter is passed over.
    /// </summary>
    internal sealed class HttpServiceError
    {
        #region Constants

        /// <summary>An error that names neither.</summary>
        public static readonly HttpServiceError NONE = new(null, null);

        private const int MAXIMUM_CODE = 64;

        private const int MAXIMUM_PARAMETER = 128;

        #endregion

        #region Constructors

        private HttpServiceError(string? code, string? parameter)
        {
            Code = code;
            Parameter = parameter;
        }

        #endregion

        #region Functions

        /// <summary>
        /// Reads the body of a refusal.
        /// </summary>
        /// <param name="text">The body, as it came.</param>
        /// <returns>Its words; <see cref="NONE"/> for what is no such error.</returns>
        public static HttpServiceError Read(string text)
        {
            try
            {
                using var document = JsonDocument.Parse(text);
                return document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty("error", out var error) ? Of(error) : NONE;
            }
            catch (JsonException)
            {
                return NONE;
            }
        }

        /// <summary>
        /// The words of an error's object.
        /// </summary>
        /// <param name="error">The object with <c>code</c> and <c>param</c>.</param>
        /// <returns>Its words.</returns>
        public static HttpServiceError Of(JsonElement error)
        {
            return error.ValueKind != JsonValueKind.Object ? NONE : new HttpServiceError(Word(error, "code", MAXIMUM_CODE), Word(error, "param", MAXIMUM_PARAMETER));
        }

        private static string? Word(JsonElement error, string name, int maximumLength)
        {
            if (!error.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String || value.GetString() is not { Length: > 0 } word || word.Length > maximumLength)
                return null;

            return word.All(letter => char.IsAsciiLetterOrDigit(letter) || letter is '_' or '-' or '.' or '[' or ']') ? word : null;
        }

        #endregion

        #region Properties

        /// <summary>The service's code of the error; null when it gave none.</summary>
        public string? Code { get; }

        /// <summary>The parameter of the request the error is about; null when it named none.</summary>
        public string? Parameter { get; }

        #endregion
    }
}
