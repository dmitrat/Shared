using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Messages;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using OutWit.Shared.Intelligence.Providers;

namespace OutWit.Shared.Intelligence.Provider.Anthropic
{
    /// <summary>
    /// Sends structured requests to the Claude Messages API through the official SDK and reports the answer or a
    /// categorized failure. Vendor error bodies and the key never leave it: failures carry a category and a status,
    /// logs carry metrics only.
    /// </summary>
    public sealed class IntelligenceProviderAnthropic : IIntelligenceStreamingProvider
    {
        #region Constants

        /// <summary>
        /// The provider key.
        /// </summary>
        public const string PROVIDER_KEY = "anthropic";

        /// <summary>
        /// The name shown to people.
        /// </summary>
        public const string DISPLAY_NAME = "Claude";

        /// <summary>
        /// The Messages API's own base URL, used when a connection gives none.
        /// </summary>
        public const string DEFAULT_BASE_URL = "https://api.anthropic.com";

        /// <summary>
        /// The most output tokens one request may ask for: requests are not streamed.
        /// </summary>
        public const int MAXIMUM_OUTPUT_TOKENS = 16000;

        /// <summary>
        /// The most output tokens a streamed turn may ask for.
        /// </summary>
        public const int MAXIMUM_STREAMED_OUTPUT_TOKENS = 64000;

        private static readonly IntelligenceCapabilities CAPABILITIES = IntelligenceCapabilities.Known(
            (IntelligenceCapability.Conversation, IntelligenceCapabilityState.Supported), (IntelligenceCapability.Streaming, IntelligenceCapabilityState.Supported),
            (IntelligenceCapability.ToolCalling, IntelligenceCapabilityState.Supported), (IntelligenceCapability.ParallelToolCalls, IntelligenceCapabilityState.Supported),
            (IntelligenceCapability.ToolChoice, IntelligenceCapabilityState.Supported), (IntelligenceCapability.StructuredOutput, IntelligenceCapabilityState.Supported),
            (IntelligenceCapability.StructuredOutputWithTools, IntelligenceCapabilityState.Unsupported), (IntelligenceCapability.VisionInput, IntelligenceCapabilityState.Supported),
            (IntelligenceCapability.ImageToolResults, IntelligenceCapabilityState.Supported));

        private static readonly string[] KNOWN_STOPS = ["end_turn", "max_tokens", "refusal", "tool_use", "pause_turn", "stop_sequence"];

        #endregion

        #region Fields

        private readonly IntelligenceConnection m_connection;
        private readonly IIntelligenceKeySource m_keys;
        private readonly HttpClient m_client;
        private readonly ILogger m_logger;

        #endregion

        #region Constructors

        /// <summary>
        /// Creates a provider over a connection; the HTTP client is the caller's and is not disposed here.
        /// </summary>
        /// <param name="connection">The connection, copied: later changes to it do not reach this provider.</param>
        /// <param name="keys">Where the key is read, once a request.</param>
        /// <param name="client">The HTTP client requests go through.</param>
        /// <param name="logger">Optional safe request metrics.</param>
        /// <exception cref="ArgumentNullException">A required argument is null.</exception>
        public IntelligenceProviderAnthropic(IntelligenceConnection connection, IIntelligenceKeySource keys, HttpClient client, ILogger? logger = null)
        {
            m_connection = (connection ?? throw new ArgumentNullException(nameof(connection))).Clone();
            m_keys = keys ?? throw new ArgumentNullException(nameof(keys));
            m_client = client ?? throw new ArgumentNullException(nameof(client));
            m_logger = logger ?? NullLogger.Instance;
        }

        #endregion

        #region Functions

        private async Task<IntelligenceResponse> SendCheckedAsync(IntelligenceRequest request, CancellationToken cancellationToken)
        {
            var label = request.Label;
            var model = ModelOf(label, request.ModelId);
            var client = await ClientAsync(label, cancellationToken).ConfigureAwait(false);
            m_logger.LogInformation("Claude request started: model {Model}, output token limit {MaximumTokens}", model, request.MaximumOutputTokens);
            var parameters = new MessageCreateParams
            {
                Model = model, MaxTokens = request.MaximumOutputTokens, System = request.Instructions,
                Messages = [new UserMessageParam { Content = request.Content }]
            };
            if (!string.IsNullOrWhiteSpace(request.Schema))
                parameters = parameters with { OutputConfig = new OutputConfig { Format = new JsonOutputFormat { Schema = Schema(request.Schema) } } };
            // The request's temperature and seed are not sent: Claude's API takes no sampling parameters.
            parameters = ThinkingPolicyAnthropic.Apply(parameters, model, request.Reasoning);

            var message = await GuardAsync(label, () => client.Messages.Create(parameters, cancellationToken), cancellationToken).ConfigureAwait(false);
            return Response(message, label);
        }

        // The model a request goes to: its own, or the connection's; a connection or a model that cannot be used sends nothing.
        private string ModelOf(string? label, string? requested)
        {
            if (m_connection.Problem() is not null)
            {
                m_logger.LogWarning("Claude connection is not usable; no request was sent");
                throw new IntelligenceTransportException(label, IntelligenceTransportErrorCode.NotConfigured);
            }

            var model = string.IsNullOrWhiteSpace(requested) ? m_connection.ModelId.Trim() : requested!.Trim();
            if (!IntelligenceModelId.IsValid(model))
                throw new IntelligenceTransportException(label, IntelligenceTransportErrorCode.NotConfigured);

            return model;
        }

        // The SDK's client over this connection, with the key read once for the request.
        private async Task<AnthropicClient> ClientAsync(string? label, CancellationToken cancellationToken)
        {
            var key = await m_keys.GetKeyAsync(cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(key) || key!.Any(char.IsControl))
            {
                m_logger.LogWarning("Claude API key is not available; no request was sent");
                throw new IntelligenceTransportException(label, IntelligenceTransportErrorCode.NotConfigured);
            }

            // The official SDK owns the wire format, authentication headers and retries of 408/409/429/5xx and
            // connection failures; the base URL is always set, so no environment variable can redirect the key.
            return new AnthropicClient
            {
                ApiKey = key.Trim(), BaseUrl = m_connection.BaseUrl ?? DEFAULT_BASE_URL, HttpClient = m_client,
                MaxRetries = m_connection.MaximumRetries, Timeout = m_connection.RequestTimeout
            };
        }

        // A call of the SDK, its failures in this boundary's categories: vendor error bodies can echo request content, so only the status leaves.
        private async Task<T> GuardAsync<T>(string? label, Func<Task<T>> call, CancellationToken cancellationToken)
        {
            var started = DateTimeOffset.UtcNow;
            try
            {
                var answer = await call().ConfigureAwait(false);
                m_logger.LogInformation("Claude response received after {DurationMs} ms", (DateTimeOffset.UtcNow - started).TotalMilliseconds);
                return answer;
            }
            catch (Exception exception) when (Failure(label, exception, cancellationToken, started) is { } failure)
            {
                throw failure;
            }
        }

        // The failure of this boundary an SDK's exception is; null for one that is not the SDK's (a cancellation the caller asked for).
        private Exception? Failure(string? label, Exception exception, CancellationToken cancellationToken, DateTimeOffset started)
        {
            switch (exception)
            {
                case AnthropicApiException api:
                    var status = (int)api.StatusCode;
                    m_logger.LogInformation("Claude HTTP response: status {StatusCode} after {DurationMs} ms", status, (DateTimeOffset.UtcNow - started).TotalMilliseconds);
                    return new IntelligenceTransportException(label, Classify(status), status);

                case AnthropicIOException:
                    return new IntelligenceTransportException(label, IntelligenceTransportErrorCode.Network);

                case OperationCanceledException when !cancellationToken.IsCancellationRequested:
                    // The SDK reports its own request timeout as a cancellation the caller did not ask for.
                    m_logger.LogInformation("Claude request timed out after {DurationMs} ms", (DateTimeOffset.UtcNow - started).TotalMilliseconds);
                    return new IntelligenceTransportException(label, IntelligenceTransportErrorCode.Timeout);

                case AnthropicInvalidDataException or JsonException:
                    return new IntelligenceEnvelopeException(label);

                default:
                    return null;
            }
        }

        // A conversation's turn, checked before anything is sent.
        private void Check(IntelligenceConversationRequest request, int maximumOutputTokens)
        {
            if (request is null)
                throw new ArgumentNullException(nameof(request));
            if (IntelligenceConversationCheck.Problem(request, maximumOutputTokens) is { } problem)
                throw new ArgumentException($"The conversation is not well formed: {problem}.", nameof(request));
        }

        private IntelligenceResponse Response(Message message, string? label)
        {
            try
            {
                var texts = new List<string>();
                foreach (var block in message.Content)
                    if (block.TryPickText(out TextBlock? text))
                        texts.Add(text.Text);
                var stop = message.StopReason?.Raw();
                // Only known categories enter logs; an unrecognized service string can carry arbitrary data.
                var safeStop = stop is not null && KNOWN_STOPS.Contains(stop) ? stop : "unknown";
                var response = new IntelligenceResponse
                {
                    Stop = stop switch
                    {
                        "end_turn" => IntelligenceStopKind.Complete,
                        "max_tokens" => IntelligenceStopKind.OutputLimit,
                        "refusal" => IntelligenceStopKind.Refused,
                        _ => IntelligenceStopKind.Incomplete
                    },
                    Text = texts.Count == 1 ? texts[0] : null,
                    ModelId = message.Model.Raw() ?? string.Empty,
                    InputTokens = Tokens(message.Usage.InputTokens),
                    OutputTokens = Tokens(message.Usage.OutputTokens)
                };
                m_logger.LogInformation("Claude result: stop {StopReason}, blocks {BlockCount}, text blocks {TextBlocks}, input {InputTokens}, output {OutputTokens}",
                    safeStop, message.Content.Count, texts.Count, response.InputTokens, response.OutputTokens);
                return response;
            }
            catch (Exception exception) when (exception is AnthropicInvalidDataException or JsonException or InvalidOperationException)
            {
                throw new IntelligenceEnvelopeException(label);
            }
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

        internal static Dictionary<string, JsonElement> Schema(string schema)
        {
            try
            {
                // Cut to what Claude's structured outputs take first: the C# SDK sends a schema as it is given.
                var cut = SchemaPolicyAnthropic.Cut(JsonNode.Parse(schema) as JsonObject ?? throw new InvalidOperationException("not an object"));
                using var document = JsonDocument.Parse(cut.ToJsonString());
                return document.RootElement.EnumerateObject().ToDictionary(property => property.Name, property => property.Value.Clone(), StringComparer.Ordinal);
            }
            catch (Exception exception) when (exception is JsonException or InvalidOperationException)
            {
                throw new ArgumentException("The answer's schema is not a JSON object.", nameof(schema));
            }
        }

        private static int Tokens(long? count)
        {
            return count is >= 0 and <= int.MaxValue ? (int)count.Value : 0;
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
            if (!Enum.IsDefined(request.Reasoning))
                throw new ArgumentOutOfRangeException(nameof(request), "The reasoning is not one of IntelligenceReasoning's.");
            using (m_logger.BeginScope(new Dictionary<string, object> { ["IntelligenceLabel"] = request.Label ?? string.Empty }))
                return await SendCheckedAsync(request, cancellationToken).ConfigureAwait(false);
        }

        /// <inheritdoc />
        public string ProviderKey => PROVIDER_KEY;

        #endregion

        #region IIntelligenceConversationProvider

        /// <inheritdoc />
        public async Task<IntelligenceConversationResponse> ConverseAsync(IntelligenceConversationRequest request, CancellationToken cancellationToken = default)
        {
            Check(request, MAXIMUM_OUTPUT_TOKENS);
            using (m_logger.BeginScope(new Dictionary<string, object> { ["IntelligenceLabel"] = request.Label ?? string.Empty }))
            {
                var model = ModelOf(request.Label, request.ModelId);
                var parameters = AnthropicConversationWire.Parameters(request, model);
                var client = await ClientAsync(request.Label, cancellationToken).ConfigureAwait(false);
                m_logger.LogInformation("Claude conversation turn started: model {Model}, {Messages} messages, {Tools} tools", model, request.Messages.Count, request.Tools.Count);
                var message = await GuardAsync(request.Label, () => client.Messages.Create(parameters, cancellationToken), cancellationToken).ConfigureAwait(false);
                try
                {
                    return AnthropicConversationWire.Response(message);
                }
                catch (Exception exception) when (exception is AnthropicInvalidDataException or JsonException or InvalidOperationException or KeyNotFoundException)
                {
                    throw new IntelligenceEnvelopeException(request.Label);
                }
            }
        }

        /// <inheritdoc />
        public IntelligenceCapabilities Capabilities => CAPABILITIES.Clone();

        #endregion

        #region IIntelligenceStreamingProvider

        /// <inheritdoc />
        public async IAsyncEnumerable<IntelligenceStreamEvent> StreamAsync(IntelligenceConversationRequest request, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            Check(request, MAXIMUM_STREAMED_OUTPUT_TOKENS);
            var model = ModelOf(request.Label, request.ModelId);
            var parameters = AnthropicConversationWire.Parameters(request, model);
            var client = await ClientAsync(request.Label, cancellationToken).ConfigureAwait(false);
            m_logger.LogInformation("Claude streamed turn started: model {Model}, {Messages} messages, {Tools} tools", model, request.Messages.Count, request.Tools.Count);

            var assembler = new IntelligenceStreamAssembler(request.CorrelationId);
            var reader = new AnthropicStreamReader(assembler);
            var started = DateTimeOffset.UtcNow;
            await using var events = client.Messages.CreateStreaming(parameters, cancellationToken).GetAsyncEnumerator(cancellationToken);
            var isBegun = false;
            while (true)
            {
                bool has;
                Exception? failure = null;
                try
                {
                    has = await events.MoveNextAsync().ConfigureAwait(false);
                }
                catch (Exception exception) when ((failure = Failure(request.Label, exception, cancellationToken, started)) is not null)
                {
                    has = false;
                }

                // A request that reached no answer throws; one whose answer began and broke off ends with a failure.
                if (failure is not null && !isBegun)
                    throw failure;

                if (!isBegun)
                {
                    isBegun = true;
                    yield return assembler.Started();
                }

                if (failure is not null || !has)
                {
                    yield return assembler.Failed(failure is IntelligenceTransportException transport ? transport.Code : failure is null ? IntelligenceTransportErrorCode.Network : null);
                    yield break;
                }

                foreach (var item in reader.Read(events.Current.Json))
                    yield return item;

                if (reader.IsEnded)
                    yield break;
            }
        }

        /// <inheritdoc />
        public IntelligenceDescriptor Descriptor => new IntelligenceDescriptor
        {
            ProviderKey = PROVIDER_KEY, DisplayName = DISPLAY_NAME, DefaultModelId = m_connection.ModelId
        };

        #endregion
    }
}
