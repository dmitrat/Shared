using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using OutWit.Shared.Intelligence.Http;
using OutWit.Shared.Intelligence.Providers;
using OutWit.Shared.Intelligence.Providers.Exceptions;
using OutWit.Shared.Intelligence.Providers.Interfaces;
using OutWit.Shared.Intelligence.Providers.Model;
using OutWit.Shared.Intelligence.Providers.Utils;

namespace OutWit.Shared.Intelligence.Provider.OpenAI
{
    /// <summary>
    /// Sends structured requests to an OpenAI-compatible Chat Completions service and reports the answer or a
    /// categorized failure: OpenAI's own service, or a server people run themselves (Ollama, LM Studio, vLLM,
    /// llama.cpp). A conversation goes to OpenAI's own service over its Responses API. The key is optional; vendor error bodies and the key never leave it, logs carry metrics only.
    /// </summary>
    public sealed class IntelligenceProviderOpenAI : IIntelligenceStreamingProvider, IIntelligenceModelCatalog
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
        public static readonly TimeSpan MAXIMUM_RETRY_AFTER = HttpTransport.MAXIMUM_RETRY_AFTER;

        // OpenAI's own service takes the output limit as max_completion_tokens (newer models refuse max_tokens);
        // the servers that copy its protocol take max_tokens.
        private const string OPENAI_HOST = "api.openai.com";

        private const string CHAT = "/chat/completions";

        private const string MODELS = "/models";

        private const string MODELS_LABEL = "models";

        // What OpenAI's own service is known to do; a compatible server is known only to hold a conversation.
        private static readonly IntelligenceCapabilities OPENAI_CAPABILITIES = IntelligenceCapabilities.Known(
            (IntelligenceCapability.Conversation, IntelligenceCapabilityState.Supported), (IntelligenceCapability.Streaming, IntelligenceCapabilityState.Supported),
            (IntelligenceCapability.ToolCalling, IntelligenceCapabilityState.Supported), (IntelligenceCapability.ParallelToolCalls, IntelligenceCapabilityState.Supported),
            (IntelligenceCapability.ToolChoice, IntelligenceCapabilityState.Supported), (IntelligenceCapability.StructuredOutput, IntelligenceCapabilityState.Supported),
            (IntelligenceCapability.StructuredOutputWithTools, IntelligenceCapabilityState.Supported), (IntelligenceCapability.ImageToolResults, IntelligenceCapabilityState.Supported));

        private static readonly IntelligenceCapabilities COMPATIBLE_CAPABILITIES = IntelligenceCapabilities.Known(
            (IntelligenceCapability.Conversation, IntelligenceCapabilityState.Supported), (IntelligenceCapability.Streaming, IntelligenceCapabilityState.Supported),
            (IntelligenceCapability.StructuredOutputWithTools, IntelligenceCapabilityState.Unsupported), (IntelligenceCapability.ImageToolResults, IntelligenceCapabilityState.Unsupported));

        private static readonly string[] KNOWN_FINISHES = ["stop", "length", "content_filter", "tool_calls", "function_call"];

        // OpenAI's own models differ in the least thinking they take: gpt-5.1 and later none, gpt-5 minimal, the
        // o-series low, and a model that does not think takes no effort at all. A request for none that one of them
        // refuses is asked again with the next.
        internal static readonly string?[] LEAST_EFFORTS = ["none", "minimal", "low", null];

        #endregion

        #region Fields

        private readonly IntelligenceConnection m_connection;
        private readonly ILogger m_logger;
        private readonly TransportOpenAI m_transport;
        private readonly ResponsesClientOpenAI m_responses;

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
            m_logger = logger ?? NullLogger.Instance;
            m_transport = new TransportOpenAI(m_connection, keys ?? throw new ArgumentNullException(nameof(keys)),
                client ?? throw new ArgumentNullException(nameof(client)), m_logger, delay ?? throw new ArgumentNullException(nameof(delay)), maximumResponseBytes);
            m_responses = new ResponsesClientOpenAI(m_transport, BaseUrl(), m_connection.IsPromptCached, m_logger);
        }

        #endregion

        #region Functions

        private async Task<IntelligenceResponse> SendCheckedAsync(IntelligenceRequest request, string body, CancellationToken cancellationToken)
        {
            return Response(await m_transport.PostAsync(request.Label, BaseUrl() + CHAT, body, cancellationToken).ConfigureAwait(false), request.Label);
        }

        // A request for no thinking to OpenAI's own service goes with the least effort the model takes; any other as it is.
        private Task<IntelligenceResponse> SendLeastAsync(IntelligenceRequest request, string model, CancellationToken cancellationToken)
        {
            return WithLeastAsync(EffortsOf(request.Reasoning), effort => SendCheckedAsync(request, Body(request, model, effort), cancellationToken));
        }

        private string Body(IntelligenceRequest request, string model, string? effort)
        {
            var messages = new JsonArray();
            if (!string.IsNullOrWhiteSpace(request.Instructions))
                messages.Add(new JsonObject { ["role"] = "system", ["content"] = request.Instructions });
            messages.Add(new JsonObject { ["role"] = "user", ["content"] = request.Content });
            var body = new JsonObject { ["model"] = model, ["messages"] = messages, ["stream"] = false };
            body[IsOpenAI() ? "max_completion_tokens" : "max_tokens"] = request.MaximumOutputTokens;
            // The protocol's own control of thinking; Ollama and LM Studio honour it too (none turns the thinking off).
            if (effort is not null)
                body["reasoning_effort"] = effort;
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

        internal static string EffortOf(IntelligenceReasoning reasoning) => reasoning switch
        {
            IntelligenceReasoning.None => "none",
            IntelligenceReasoning.Low => "low",
            IntelligenceReasoning.Medium => "medium",
            IntelligenceReasoning.High => "high",
            _ => throw new ArgumentOutOfRangeException(nameof(reasoning), reasoning, "a reasoning that sends no effort")
        };

        // The effort a compatible server is asked with; null to name none.
        private static string? NamedEffortOf(IntelligenceReasoning reasoning)
        {
            return reasoning == IntelligenceReasoning.Default ? null : EffortOf(reasoning);
        }

        private IntelligenceResponse Response(string text, string? label)
        {
            try
            {
                using var document = JsonDocument.Parse(text);
                var root = document.RootElement;
                var choice = root.GetProperty("choices")[0];
                var message = choice.GetProperty("message");
                var content = message.TryGetProperty("content", out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
                var refused = message.TryGetProperty("refusal", out var refusal) && refusal.ValueKind == JsonValueKind.String && refusal.GetString() is { Length: > 0 };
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
                    ModelId = root.TryGetProperty("model", out var model) && model.ValueKind == JsonValueKind.String ? model.GetString() ?? string.Empty : string.Empty,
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

        private string BaseUrl()
        {
            return (m_connection.BaseUrl ?? DEFAULT_BASE_URL).TrimEnd('/');
        }

        private bool IsOpenAI()
        {
            return Uri.TryCreate(BaseUrl(), UriKind.Absolute, out var uri) && string.Equals(uri.Host, OPENAI_HOST, StringComparison.OrdinalIgnoreCase);
        }

        // A conversation's turn, checked before anything is sent; the model it goes to.
        private string Prepare(IntelligenceConversationRequest request)
        {
            if (request is null)
                throw new ArgumentNullException(nameof(request));
            if (IntelligenceConversationCheck.Problem(request, MAXIMUM_OUTPUT_TOKENS) is { } problem)
                throw new ArgumentException($"The conversation is not well formed: {problem}.", nameof(request));
            if (request.Temperature is { } temperature && (!double.IsFinite(temperature) || temperature < 0))
                throw new ArgumentOutOfRangeException(nameof(request), "The temperature must be a finite number of at least 0.");
            if (m_connection.Problem() is not null)
                throw new IntelligenceTransportException(request.Label, IntelligenceTransportErrorCode.NotConfigured);

            var model = string.IsNullOrWhiteSpace(request.ModelId) ? m_connection.ModelId.Trim() : request.ModelId.Trim();
            if (!IntelligenceModelId.IsValid(model))
                throw new IntelligenceTransportException(request.Label, IntelligenceTransportErrorCode.NotConfigured);

            return model;
        }

        // The efforts a request is asked with, in turn: OpenAI's own service is asked for no thinking with the least its
        // model takes, and at last with none named. Any 400 moves to the next: the service's words are not read.
        private IReadOnlyList<string?> EffortsOf(IntelligenceReasoning reasoning)
        {
            if (reasoning == IntelligenceReasoning.Default)
                return [null];

            return reasoning == IntelligenceReasoning.None && IsOpenAI() ? LEAST_EFFORTS : [NamedEffortOf(reasoning)];
        }

        private async Task<T> WithLeastAsync<T>(IReadOnlyList<string?> efforts, Func<string?, Task<T>> ask)
        {
            for (var step = 0; ; step++)
            {
                try
                {
                    return await ask(efforts[step]).ConfigureAwait(false);
                }
                catch (IntelligenceTransportException exception) when (exception.StatusCode == (int)HttpStatusCode.BadRequest && !exception.IsContextFull && step + 1 < efforts.Count)
                {
                    m_logger.LogInformation("The service refused the effort {Effort}; asked again with {Next}", efforts[step], efforts[step + 1]);
                }
            }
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
                var model = string.IsNullOrWhiteSpace(request.ModelId) ? m_connection.ModelId.Trim() : request.ModelId.Trim();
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
            ProviderKey = PROVIDER_KEY, DisplayName = DISPLAY_NAME, DefaultModelId = m_connection.ModelId, IsHosted = IntelligenceAddress.IsHosted(BaseUrl())
        };

        #endregion

        #region IIntelligenceConversationProvider

        /// <inheritdoc />
        public async Task<IntelligenceConversationResponse> ConverseAsync(IntelligenceConversationRequest request, CancellationToken cancellationToken = default)
        {
            var model = Prepare(request);
            using (m_logger.BeginScope(new Dictionary<string, object> { ["IntelligenceLabel"] = request.Label ?? string.Empty }))
            {
                m_logger.LogInformation("Conversation turn started: model {Model}, {Messages} messages, {Tools} tools", model, request.Messages.Count, request.Tools.Count);
                try
                {
                    if (IsOpenAI())
                        return await m_responses.ConverseAsync(request, model, cancellationToken).ConfigureAwait(false);

                    var text = await m_transport.PostAsync(request.Label, BaseUrl() + CHAT, ConversationWireOpenAI.Body(request, model, NamedEffortOf(request.Reasoning), stream: false),
                        cancellationToken).ConfigureAwait(false);
                    return ConversationWireOpenAI.Response(text, request.Label);
                }
                catch (IntelligenceEnvelopeException exception) when (exception.Label is null && request.Label is not null)
                {
                    throw new IntelligenceEnvelopeException(request.Label);
                }
            }
        }

        /// <inheritdoc />
        public IntelligenceCapabilities Capabilities => (IsOpenAI() ? OPENAI_CAPABILITIES : COMPATIBLE_CAPABILITIES).Clone();

        #endregion

        #region IIntelligenceStreamingProvider

        /// <inheritdoc />
        public async IAsyncEnumerable<IntelligenceStreamEvent> StreamAsync(IntelligenceConversationRequest request, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var model = Prepare(request);
            m_logger.LogInformation("Streamed turn started: model {Model}, {Messages} messages, {Tools} tools", model, request.Messages.Count, request.Tools.Count);

            if (IsOpenAI())
            {
                await foreach (var item in m_responses.StreamAsync(request, model, cancellationToken).ConfigureAwait(false))
                    yield return item;

                yield break;
            }

            // Asked again only while no answer began: an answer once begun is never asked twice.
            using var answer = await m_transport.OpenStreamAsync(request.Label, BaseUrl() + CHAT,
                ConversationWireOpenAI.Body(request, model, NamedEffortOf(request.Reasoning), stream: true), cancellationToken).ConfigureAwait(false);
            var stream = await answer.Response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            var assembler = new IntelligenceStreamAssembler(request.CorrelationId);
            await foreach (var item in StreamReaderOpenAI.ReadAsync(stream, assembler, answer.Timeout, m_transport.RequestTimeout, m_transport.MaximumResponseBytes, cancellationToken).ConfigureAwait(false))
                yield return item;
        }

        #endregion

        #region IIntelligenceModelCatalog

        /// <inheritdoc />
        public async Task<IntelligenceModelList> ListAsync(CancellationToken cancellationToken = default)
        {
            if (m_connection.ServiceProblem() is not null)
                return IntelligenceModelList.Failed(IntelligenceTransportErrorCode.NotConfigured);

            try
            {
                var text = await m_transport.GetAsync(MODELS_LABEL, BaseUrl() + MODELS, cancellationToken).ConfigureAwait(false);
                return IntelligenceModelList.Of(Models(text));
            }
            catch (IntelligenceTransportException exception)
            {
                return IntelligenceModelList.Failed(exception.Code, exception.StatusCode);
            }
            catch (Exception exception) when (exception is IntelligenceEnvelopeException or JsonException or InvalidOperationException or KeyNotFoundException)
            {
                return IntelligenceModelList.Unreadable();
            }
        }

        /// <inheritdoc />
        public async Task<IntelligenceModelInfo?> FindAsync(string? modelId, CancellationToken cancellationToken = default)
        {
            modelId = string.IsNullOrWhiteSpace(modelId) ? m_connection.ModelId.Trim() : modelId;
            var list = await ListAsync(cancellationToken).ConfigureAwait(false);
            return list.Models.FirstOrDefault(model => string.Equals(model.Id, modelId, StringComparison.Ordinal));
        }

        // The protocol lists names and nothing of what a model can do: that stays not known.
        private static List<IntelligenceModelInfo> Models(string text)
        {
            using var document = JsonDocument.Parse(text);
            return document.RootElement.GetProperty("data").EnumerateArray()
                .Select(model => model.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String ? id.GetString() : null)
                .Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => new IntelligenceModelInfo { Id = id!, DisplayName = id! })
                .OrderBy(model => model.Id, StringComparer.OrdinalIgnoreCase).ToList();
        }

        #endregion
    }
}
