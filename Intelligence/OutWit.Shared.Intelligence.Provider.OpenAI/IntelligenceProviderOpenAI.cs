using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using OutWit.Shared.Intelligence.Providers;

namespace OutWit.Shared.Intelligence.Provider.OpenAI
{
    /// <summary>
    /// Sends structured requests to an OpenAI-compatible Chat Completions service and reports the answer or a
    /// categorized failure: OpenAI's own service, or a server people run themselves (Ollama, LM Studio, vLLM,
    /// llama.cpp). The key is optional; vendor error bodies and the key never leave it, logs carry metrics only.
    /// </summary>
    public sealed class IntelligenceProviderOpenAI : IIntelligenceProvider
    {
        #region Constants

        /// <summary>
        /// The provider key.
        /// </summary>
        public const string PROVIDER_KEY = "openai";

        /// <summary>
        /// The name shown to people.
        /// </summary>
        public const string DISPLAY_NAME = "OpenAI-compatible";

        /// <summary>
        /// OpenAI's own base URL, used when a connection gives none; a local server's looks like
        /// <c>http://host:11434/v1</c> (Ollama) or <c>http://host:1234/v1</c> (LM Studio).
        /// </summary>
        public const string DEFAULT_BASE_URL = "https://api.openai.com/v1";

        /// <summary>
        /// The most output tokens one request may ask for.
        /// </summary>
        public const int MAXIMUM_OUTPUT_TOKENS = 128000;

        /// <summary>
        /// The largest answer envelope read; a larger one is a failure to read the envelope.
        /// </summary>
        public const int MAXIMUM_RESPONSE_BYTES = 16 * 1024 * 1024;

        /// <summary>
        /// The longest wait a service's Retry-After may ask for before a retry.
        /// </summary>
        public static readonly TimeSpan MAXIMUM_RETRY_AFTER = TimeSpan.FromSeconds(30);

        // OpenAI's own service takes the output limit as max_completion_tokens (newer models refuse max_tokens);
        // the servers that copy its protocol take max_tokens.
        private const string OPENAI_HOST = "api.openai.com";

        private static readonly string[] KNOWN_FINISHES = ["stop", "length", "content_filter", "tool_calls", "function_call"];

        // OpenAI's own models differ in the least thinking they take: gpt-5.1 and later none, gpt-5 minimal, the
        // o-series low. A request for none that one of them refuses is asked again with the next.
        private static readonly string[] LEAST_EFFORTS = ["none", "minimal", "low"];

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

        /// <summary>
        /// Creates a provider over a connection; the HTTP client is the caller's and is not disposed here.
        /// </summary>
        /// <param name="connection">The connection, copied: later changes to it do not reach this provider.</param>
        /// <param name="keys">Where the key is read, once a request; it may give none.</param>
        /// <param name="client">The HTTP client requests go through. Its own timeout should be infinite.</param>
        /// <param name="logger">Optional safe request metrics.</param>
        /// <exception cref="ArgumentNullException">A required argument is null.</exception>
        public IntelligenceProviderOpenAI(IntelligenceConnection connection, IIntelligenceKeySource keys, HttpClient client, ILogger? logger = null)
            : this(connection, keys, client, logger, Task.Delay, MAXIMUM_RESPONSE_BYTES)
        {
        }

        internal IntelligenceProviderOpenAI(IntelligenceConnection connection, IIntelligenceKeySource keys, HttpClient client, ILogger? logger,
            Func<TimeSpan, CancellationToken, Task> delay, int maximumResponseBytes)
        {
            m_connection = (connection ?? throw new ArgumentNullException(nameof(connection))).Clone();
            m_keys = keys ?? throw new ArgumentNullException(nameof(keys));
            m_client = client ?? throw new ArgumentNullException(nameof(client));
            m_logger = logger ?? NullLogger.Instance;
            m_delay = delay ?? throw new ArgumentNullException(nameof(delay));
            m_maximumResponseBytes = maximumResponseBytes;
        }

        #endregion

        #region Functions

        private async Task<IntelligenceResponse> SendCheckedAsync(IntelligenceRequest request, string body, CancellationToken cancellationToken)
        {
            var label = request.Label;
            var key = await m_keys.GetKeyAsync(cancellationToken).ConfigureAwait(false);
            if (key is not null && key.Any(char.IsControl))
            {
                m_logger.LogWarning("The service's key is malformed; no request was sent");
                throw new IntelligenceTransportException(label, IntelligenceTransportErrorCode.NotConfigured);
            }
            var url = BaseUrl() + "/chat/completions";

            for (var attempt = 0; ; attempt++)
            {
                var started = DateTimeOffset.UtcNow;
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(m_connection.RequestTimeout);
                using var message = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
                if (!string.IsNullOrWhiteSpace(key))
                    message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key.Trim());

                HttpResponseMessage response;
                try
                {
                    response = await m_client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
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

                using (response)
                {
                    var status = (int)response.StatusCode;
                    m_logger.LogInformation("The service answered: status {StatusCode} after {DurationMs} ms", status, (DateTimeOffset.UtcNow - started).TotalMilliseconds);
                    if (response.IsSuccessStatusCode)
                    {
                        string text;
                        try
                        {
                            text = await ReadBoundedAsync(response.Content, timeout.Token).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                        {
                            throw new IntelligenceTransportException(label, IntelligenceTransportErrorCode.Timeout);
                        }
                        catch (HttpRequestException)
                        {
                            throw new IntelligenceTransportException(label, IntelligenceTransportErrorCode.Network);
                        }
                        return Response(text, label);
                    }
                    // Vendor error bodies can echo request content; only the status leaves this boundary.
                    if (IsTransient(status) && attempt < m_connection.MaximumRetries)
                    {
                        await m_delay(RetryAfter(response) ?? Backoff(attempt), cancellationToken).ConfigureAwait(false);
                        continue;
                    }
                    throw new IntelligenceTransportException(label, Classify(status), status);
                }
            }
        }

        // A request for no thinking to OpenAI's own service goes with the least effort the model takes; any other as it is.
        private async Task<IntelligenceResponse> SendLeastAsync(IntelligenceRequest request, string model, CancellationToken cancellationToken)
        {
            if (request.Reasoning != IntelligenceReasoning.None || !IsOpenAI())
                return await SendCheckedAsync(request, Body(request, model), cancellationToken).ConfigureAwait(false);

            for (var step = 0; ; step++)
            {
                try
                {
                    return await SendCheckedAsync(request, Body(request, model, LEAST_EFFORTS[step]), cancellationToken).ConfigureAwait(false);
                }
                catch (IntelligenceTransportException exception) when (exception.StatusCode == (int)HttpStatusCode.BadRequest && step + 1 < LEAST_EFFORTS.Length)
                {
                    m_logger.LogInformation("The service refused the effort {Effort}; asked again with {Next}", LEAST_EFFORTS[step], LEAST_EFFORTS[step + 1]);
                }
            }
        }

        private string Body(IntelligenceRequest request, string model, string? effort = null)
        {
            var messages = new JsonArray();
            if (!string.IsNullOrWhiteSpace(request.Instructions))
                messages.Add(new JsonObject { ["role"] = "system", ["content"] = request.Instructions });
            messages.Add(new JsonObject { ["role"] = "user", ["content"] = request.Content });
            var body = new JsonObject { ["model"] = model, ["messages"] = messages, ["stream"] = false };
            body[IsOpenAI() ? "max_completion_tokens" : "max_tokens"] = request.MaximumOutputTokens;
            // The protocol's own control of thinking; Ollama and LM Studio honour it too (none turns the thinking off).
            if (request.Reasoning != IntelligenceReasoning.Default)
                body["reasoning_effort"] = effort ?? EffortOf(request.Reasoning);
            if (request.Temperature is { } temperature)
                body["temperature"] = temperature;
            if (request.Seed is { } seed)
                body["seed"] = seed;
            if (!string.IsNullOrWhiteSpace(request.Schema))
            {
                JsonNode? schema;
                try
                {
                    schema = JsonNode.Parse(request.Schema);
                }
                catch (JsonException)
                {
                    schema = null;
                }
                if (schema is not JsonObject)
                    throw new ArgumentException("The answer's schema is not a JSON object.", nameof(request));
                body["response_format"] = new JsonObject
                {
                    ["type"] = "json_schema",
                    ["json_schema"] = new JsonObject { ["name"] = "answer", ["schema"] = schema }
                };
            }
            return body.ToJsonString();
        }

        private static string EffortOf(IntelligenceReasoning reasoning) => reasoning switch
        {
            IntelligenceReasoning.None => "none",
            IntelligenceReasoning.Low => "low",
            IntelligenceReasoning.Medium => "medium",
            IntelligenceReasoning.High => "high",
            _ => throw new ArgumentOutOfRangeException(nameof(reasoning), reasoning, "a reasoning that sends no effort")
        };

        private IntelligenceResponse Response(string text, string? label)
        {
            try
            {
                using var document = JsonDocument.Parse(text);
                var root = document.RootElement;
                var choice = root.GetProperty("choices")[0];
                var message = choice.GetProperty("message");
                var content = message.TryGetProperty("content", out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
                var refused = message.TryGetProperty("refusal", out var refusal) && refusal.ValueKind == JsonValueKind.String && refusal.GetString()!.Length > 0;
                var finish = choice.TryGetProperty("finish_reason", out var reason) && reason.ValueKind == JsonValueKind.String ? reason.GetString() : null;
                var response = new IntelligenceResponse
                {
                    Stop = refused ? IntelligenceStopKind.Refused : finish switch
                    {
                        "stop" => IntelligenceStopKind.Complete,
                        "length" => IntelligenceStopKind.OutputLimit,
                        "content_filter" => IntelligenceStopKind.Refused,
                        _ => IntelligenceStopKind.Incomplete
                    },
                    Text = refused ? null : content,
                    ModelId = root.TryGetProperty("model", out var model) && model.ValueKind == JsonValueKind.String ? model.GetString()! : string.Empty,
                    InputTokens = Tokens(root, "prompt_tokens"),
                    OutputTokens = Tokens(root, "completion_tokens")
                };
                // Only known categories enter logs; an unrecognized service string can carry arbitrary data.
                var safeFinish = refused ? "refusal" : finish is not null && KNOWN_FINISHES.Contains(finish) ? finish : "unknown";
                m_logger.LogInformation("The service's result: finish {FinishReason}, input {InputTokens}, output {OutputTokens}",
                    safeFinish, response.InputTokens, response.OutputTokens);
                return response;
            }
            catch (Exception exception) when (exception is JsonException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException)
            {
                throw new IntelligenceEnvelopeException(label);
            }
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

        private string BaseUrl()
        {
            return (m_connection.BaseUrl ?? DEFAULT_BASE_URL).TrimEnd('/');
        }

        private bool IsOpenAI()
        {
            return Uri.TryCreate(BaseUrl(), UriKind.Absolute, out var uri) && string.Equals(uri.Host, OPENAI_HOST, StringComparison.OrdinalIgnoreCase);
        }

        private static TimeSpan? RetryAfter(HttpResponseMessage response)
        {
            var delta = response.Headers.RetryAfter?.Delta;
            if (delta is null || delta.Value < TimeSpan.Zero)
                return null;
            return delta.Value > MAXIMUM_RETRY_AFTER ? MAXIMUM_RETRY_AFTER : delta.Value;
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

        private static int Tokens(JsonElement root, string name)
        {
            if (!root.TryGetProperty("usage", out var usage) || usage.ValueKind != JsonValueKind.Object)
                return 0;
            return usage.TryGetProperty(name, out var count) && count.ValueKind == JsonValueKind.Number && count.TryGetInt32(out var tokens) && tokens >= 0 ? tokens : 0;
        }

        #endregion

        #region IIntelligenceProvider

        /// <inheritdoc />
        public async Task<IntelligenceResponse> SendAsync(IntelligenceRequest request, CancellationToken cancellationToken = default)
        {
            if (request is null)
                throw new ArgumentNullException(nameof(request));
            if (request.MaximumOutputTokens < 1 || request.MaximumOutputTokens > MAXIMUM_OUTPUT_TOKENS)
                throw new ArgumentOutOfRangeException(nameof(request), $"The output limit must be between 1 and {MAXIMUM_OUTPUT_TOKENS}.");
            if (request.Temperature is { } temperature && (!double.IsFinite(temperature) || temperature < 0))
                throw new ArgumentOutOfRangeException(nameof(request), "The temperature must be a finite number of at least 0.");
            if (!Enum.IsDefined(request.Reasoning))
                throw new ArgumentOutOfRangeException(nameof(request), "The reasoning is not one of IntelligenceReasoning's.");
            using (m_logger.BeginScope(new Dictionary<string, object> { ["IntelligenceLabel"] = request.Label ?? string.Empty }))
            {
                if (m_connection.Problem() is not null)
                {
                    m_logger.LogWarning("The connection is not usable; no request was sent");
                    throw new IntelligenceTransportException(request.Label, IntelligenceTransportErrorCode.NotConfigured);
                }
                var model = string.IsNullOrWhiteSpace(request.ModelId) ? m_connection.ModelId.Trim() : request.ModelId!.Trim();
                if (!IntelligenceModelId.IsValid(model))
                    throw new IntelligenceTransportException(request.Label, IntelligenceTransportErrorCode.NotConfigured);
                m_logger.LogInformation("Request started: model {Model}, output token limit {MaximumTokens}", model, request.MaximumOutputTokens);
                try
                {
                    return await SendLeastAsync(request, model, cancellationToken).ConfigureAwait(false);
                }
                catch (IntelligenceEnvelopeException exception) when (exception.Label is null && request.Label is not null)
                {
                    throw new IntelligenceEnvelopeException(request.Label);
                }
            }
        }

        /// <inheritdoc />
        public string ProviderKey => PROVIDER_KEY;

        /// <inheritdoc />
        public IntelligenceDescriptor Descriptor => new IntelligenceDescriptor
        {
            ProviderKey = PROVIDER_KEY, DisplayName = DISPLAY_NAME, DefaultModelId = m_connection.ModelId
        };

        #endregion
    }
}
