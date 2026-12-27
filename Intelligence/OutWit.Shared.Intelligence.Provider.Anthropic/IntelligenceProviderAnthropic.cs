using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Anthropic;
using Anthropic.Core;
using Anthropic.Exceptions;
using Anthropic.Models.Messages;
using Anthropic.Models.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using OutWit.Shared.Intelligence.Providers;
using OutWit.Shared.Intelligence.Providers.Exceptions;
using OutWit.Shared.Intelligence.Providers.Interfaces;
using OutWit.Shared.Intelligence.Providers.Model;
using OutWit.Shared.Intelligence.Providers.Utils;

namespace OutWit.Shared.Intelligence.Provider.Anthropic
{
    /// <summary>
    /// Sends structured requests to the Claude Messages API through the official SDK and reports the answer or a
    /// categorized failure. Vendor error bodies and the key never leave it: failures carry a category and a status,
    /// logs carry metrics only.
    /// </summary>
    public sealed class IntelligenceProviderAnthropic : IIntelligenceStreamingProvider, IIntelligenceModelCatalog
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

        // The most models a page of the service's list may have, and the most pages read of it.
        private const int MODELS_ON_PAGE = 1000;

        private const int MAXIMUM_PAGES = 10;

        private const string MODELS_LABEL = "models";

        private const string BETA_HEADER = "anthropic-beta";

        private static readonly string[] KNOWN_STOPS = ["end_turn", "max_tokens", "refusal", "tool_use", "pause_turn", "stop_sequence", "model_context_window_exceeded"];

        #endregion

        #region Fields

        private readonly IntelligenceConnection m_connection;
        private readonly IntelligenceCapabilities m_capabilities;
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

            m_capabilities = ModelsAnthropic.Capabilities(m_connection.ModelId.Trim());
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
            var (client, wait) = await ClientAsync(label, cancellationToken).ConfigureAwait(false);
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

            var message = await GuardAsync(label, wait, () => client.Messages.Create(parameters, cancellationToken), cancellationToken).ConfigureAwait(false);
            return Response(message, label);
        }

        // The service asked for its models, its failures in this boundary's categories; a connection needs no model for it.
        private async Task<T> AskModelsAsync<T>(Func<IAnthropicClient, Task<T>> ask, CancellationToken cancellationToken)
        {
            if (m_connection.ServiceProblem() is not null)
                throw new IntelligenceTransportException(MODELS_LABEL, IntelligenceTransportErrorCode.NotConfigured);

            var (client, wait) = await ClientAsync(MODELS_LABEL, cancellationToken).ConfigureAwait(false);
            return await GuardAsync(MODELS_LABEL, wait, () => ask(client), cancellationToken).ConfigureAwait(false);
        }

        private static async Task<List<IntelligenceModelInfo>> ModelsAsync(IAnthropicClient client, CancellationToken cancellationToken)
        {
            var models = new List<IntelligenceModelInfo>();
            var page = await client.Models.List(new ModelListParams { Limit = MODELS_ON_PAGE }, cancellationToken).ConfigureAwait(false);
            for (var read = 1; ; read++)
            {
                models.AddRange(page.Items.Select(ModelsAnthropic.Info).Where(model => model.Id.Length > 0));
                if (read == MAXIMUM_PAGES || !page.HasNext())
                    return models;

                page = await page.Next(cancellationToken).ConfigureAwait(false);
            }
        }

        // The model a request goes to: its own, or the connection's; a connection or a model that cannot be used sends nothing.
        private string ModelOf(string? label, string? requested)
        {
            if (m_connection.Problem() is not null)
            {
                m_logger.LogWarning("Claude connection is not usable; no request was sent");
                throw new IntelligenceTransportException(label, IntelligenceTransportErrorCode.NotConfigured);
            }

            var model = string.IsNullOrWhiteSpace(requested) ? m_connection.ModelId.Trim() : requested.Trim();
            if (!IntelligenceModelId.IsValid(model))
                throw new IntelligenceTransportException(label, IntelligenceTransportErrorCode.NotConfigured);

            return model;
        }

        // The SDK's client over this connection, with the key read once for the request, and what tells how long the service
        // asks to wait.
        private async Task<(AnthropicClient Client, RetryAfterAnthropic Wait)> ClientAsync(string? label, CancellationToken cancellationToken)
        {
            var key = await m_keys.GetKeyAsync(cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(key) || key.Any(char.IsControl))
            {
                m_logger.LogWarning("Claude API key is not available; no request was sent");
                throw new IntelligenceTransportException(label, IntelligenceTransportErrorCode.NotConfigured);
            }

            // The official SDK owns the wire format, authentication headers and retries of 408/409/429/5xx and
            // connection failures; the base URL is always set, so no environment variable can redirect the key, and the
            // SDK's spans hold metadata only, whatever an environment variable says: never the content.
            var wait = new RetryAfterAnthropic(m_client);
            return (new AnthropicClient
            {
                ApiKey = key.Trim(), BaseUrl = m_connection.BaseUrl ?? DEFAULT_BASE_URL, HttpClient = wait.Client(),
                MaxRetries = m_connection.MaximumRetries, Timeout = m_connection.RequestTimeout,
                OpenTelemetry = new OpenTelemetryOptions { Traces = new OpenTelemetryTraces { ContentMode = OpenTelemetryContentMode.MetadataOnly } }
            }, wait);
        }

        // A call of the SDK, its failures in this boundary's categories: vendor error bodies can echo request content, so only the status leaves.
        private async Task<T> GuardAsync<T>(string? label, RetryAfterAnthropic wait, Func<Task<T>> call, CancellationToken cancellationToken)
        {
            var started = DateTimeOffset.UtcNow;
            try
            {
                var answer = await call().ConfigureAwait(false);
                m_logger.LogInformation("Claude response received after {DurationMs} ms", (DateTimeOffset.UtcNow - started).TotalMilliseconds);
                return answer;
            }
            catch (Exception exception) when (FailureAnthropic.Of(m_logger, label, exception, started, wait.Said, cancellationToken) is { } failure)
            {
                throw failure;
            }
        }

        // A conversation's turn sent, and once more when the service would not take back the thinking in its messages: with
        // the word to drop it, or, where thinking is off and that word is refused, with none. A summary it would not take back
        // goes as text, and the thinking, which came after the summary it signed, not at all.
        private async Task<(T Answer, bool IsDropped)> AskAsync<T>(IntelligenceConversationRequest request, string model, MessageCreateParams parameters,
            IAnthropicClient client, Func<IAnthropicClient, MessageCreateParams, Task<T>> call)
        {
            var betas = ConversationWireAnthropic.Betas(request, model);
            var isSummary = false;
            try
            {
                return (await call(With(client, betas), parameters).ConfigureAwait(false), false);
            }
            catch (Exception exception) when (FailureAnthropic.IsThinkingRefused(exception))
            {
                m_logger.LogWarning("Claude did not take back its earlier thinking: something before it in the conversation changed; the turn is asked again without it");
            }
            catch (Exception exception) when (betas.Count > 0 && !request.IsCompaction && FailureAnthropic.IsSummaryRefused(exception))
            {
                isSummary = true;
                m_logger.LogWarning("Claude did not take back its summary of the conversation; the turn is asked again with the summary as text");
            }

            if (!isSummary && ThinkingPolicyAnthropic.Dropping(parameters) is { } dropping)
                return (await call(With(client, [.. betas, ThinkingPolicyAnthropic.BINDING_BETA]), dropping).ConfigureAwait(false), true);

            var bare = ConversationWireAnthropic.Parameters(ConversationWireAnthropic.WithoutThinking(request), model, m_connection.IsPromptCached);
            return (await call(With(client, request.IsCompaction ? betas : []), bare).ConfigureAwait(false), true);
        }

        private static IAnthropicClient With(IAnthropicClient client, IReadOnlyList<string> betas)
        {
            return betas.Count == 0
                ? client
                : client.WithOptions(options => options with { ExtraHeaders = new Dictionary<string, string> { [BETA_HEADER] = string.Join(',', betas) } });
        }

        // A stream read up to its first event: a refusal comes there, while the request can still be sent again.
        private static async Task<(IAsyncEnumerator<RawMessageStreamEvent> Events, bool Has)> BeginAsync(IAnthropicClient client, MessageCreateParams parameters, CancellationToken cancellationToken)
        {
            var events = client.Messages.CreateStreaming(parameters, cancellationToken).GetAsyncEnumerator(cancellationToken);
            try
            {
                return (events, await events.MoveNextAsync().ConfigureAwait(false));
            }
            catch
            {
                await events.DisposeAsync().ConfigureAwait(false);
                throw;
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
                var parameters = ConversationWireAnthropic.Parameters(request, model, m_connection.IsPromptCached);
                var (client, wait) = await ClientAsync(request.Label, cancellationToken).ConfigureAwait(false);
                m_logger.LogInformation("Claude conversation turn started: model {Model}, {Messages} messages, {Tools} tools", model, request.Messages.Count, request.Tools.Count);
                var (message, isDropped) = await GuardAsync(request.Label, wait,
                    () => AskAsync(request, model, parameters, client, (asked, sent) => asked.Messages.Create(sent, cancellationToken)), cancellationToken).ConfigureAwait(false);
                try
                {
                    var response = ConversationWireAnthropic.Response(message);
                    response.IsContinuationDropped = isDropped;
                    return response;
                }
                catch (Exception exception) when (exception is AnthropicInvalidDataException or JsonException or InvalidOperationException or KeyNotFoundException)
                {
                    throw new IntelligenceEnvelopeException(request.Label);
                }
            }
        }

        /// <inheritdoc />
        public IntelligenceCapabilities Capabilities => m_capabilities.Clone();

        #endregion

        #region IIntelligenceStreamingProvider

        /// <inheritdoc />
        public async IAsyncEnumerable<IntelligenceStreamEvent> StreamAsync(IntelligenceConversationRequest request, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            Check(request, MAXIMUM_STREAMED_OUTPUT_TOKENS);
            var model = ModelOf(request.Label, request.ModelId);
            var parameters = ConversationWireAnthropic.Parameters(request, model, m_connection.IsPromptCached);
            var (client, wait) = await ClientAsync(request.Label, cancellationToken).ConfigureAwait(false);
            m_logger.LogInformation("Claude streamed turn started: model {Model}, {Messages} messages, {Tools} tools", model, request.Messages.Count, request.Tools.Count);

            var assembler = new IntelligenceStreamAssembler(request.CorrelationId);
            var reader = new StreamReaderAnthropic(assembler);
            var started = DateTimeOffset.UtcNow;

            // The SDK's timeout ends with the answer's headers: past them, a stream that says nothing for the
            // connection's timeout is a timeout too.
            using var idle = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var limit = m_connection.RequestTimeout;
            var isLimited = limit > TimeSpan.Zero && limit.TotalMilliseconds < uint.MaxValue - 1d;
            // A request that reached no answer throws; one whose answer began and broke off ends with a failure.
            var ((begun, has), isDropped) = await GuardAsync(request.Label, wait,
                () => AskAsync(request, model, parameters, client, (asked, sent) => BeginAsync(asked, sent, idle.Token)), cancellationToken).ConfigureAwait(false);
            await using var events = begun;
            yield return assembler.Started();
            while (true)
            {
                if (!has)
                {
                    yield return assembler.Failed(IntelligenceTransportErrorCode.Network);
                    yield break;
                }

                // An event that cannot be read ends the answer as one that could not be read.
                List<IntelligenceStreamEvent>? items;
                try
                {
                    items = reader.Read(events.Current.Json);
                }
                catch (Exception exception) when (exception is KeyNotFoundException or InvalidOperationException or JsonException or FormatException)
                {
                    items = null;
                }

                if (items is null)
                {
                    yield return assembler.Failed(null);
                    yield break;
                }

                foreach (var item in items)
                {
                    if (item.Response is { } response)
                        response.IsContinuationDropped = isDropped;

                    yield return item;
                }

                if (reader.IsEnded)
                    yield break;

                Exception? failure = null;
                try
                {
                    if (isLimited)
                        idle.CancelAfter(limit);

                    has = await events.MoveNextAsync().ConfigureAwait(false);

                    // The time the caller takes with an event is not the stream's silence.
                    if (isLimited)
                        idle.CancelAfter(Timeout.InfiniteTimeSpan);
                }
                catch (Exception exception) when ((failure = FailureAnthropic.Of(m_logger, request.Label, exception, started, wait.Said, cancellationToken)) is not null)
                {
                }

                if (failure is not null)
                {
                    yield return assembler.Failed(failure is IntelligenceTransportException transport ? transport.Code : null);
                    yield break;
                }
            }
        }

        /// <inheritdoc />
        public IntelligenceDescriptor Descriptor => new IntelligenceDescriptor
        {
            ProviderKey = PROVIDER_KEY, DisplayName = DISPLAY_NAME, DefaultModelId = m_connection.ModelId, IsHosted = true
        };

        #endregion

        #region IIntelligenceModelCatalog

        /// <inheritdoc />
        public async Task<IntelligenceModelList> ListAsync(CancellationToken cancellationToken = default)
        {
            try
            {
                return IntelligenceModelList.Of(await AskModelsAsync(client => ModelsAsync(client, cancellationToken), cancellationToken).ConfigureAwait(false));
            }
            catch (IntelligenceTransportException exception)
            {
                return IntelligenceModelList.Failed(exception.Code, exception.StatusCode);
            }
            catch (Exception exception) when (exception is IntelligenceEnvelopeException or AnthropicInvalidDataException or InvalidOperationException or KeyNotFoundException)
            {
                return IntelligenceModelList.Unreadable();
            }
        }

        /// <inheritdoc />
        public async Task<IntelligenceModelInfo?> FindAsync(string? modelId, CancellationToken cancellationToken = default)
        {
            modelId = string.IsNullOrWhiteSpace(modelId) ? m_connection.ModelId.Trim() : modelId;
            if (!IntelligenceModelId.IsValid(modelId))
                return null;

            try
            {
                var model = await AskModelsAsync(client => client.Models.Retrieve(modelId, cancellationToken: cancellationToken), cancellationToken).ConfigureAwait(false);
                return ModelsAnthropic.Info(model) is { Id.Length: > 0 } info ? info : null;
            }
            catch (Exception exception) when (exception is IntelligenceTransportException or IntelligenceEnvelopeException or AnthropicInvalidDataException or InvalidOperationException
                                                  or KeyNotFoundException)
            {
                return null;
            }
        }

        #endregion
    }
}
