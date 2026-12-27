using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text.Json;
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

namespace OutWit.Shared.Intelligence.Provider.Ollama
{
    /// <summary>
    /// Holds conversations with the models of an Ollama server over its own API: the context the model is loaded with is
    /// the connection's, a conversation that does not fit is refused and never cut in silence, and a model that is loading,
    /// or not installed, is said to be. The server's error texts and the key never leave it, logs carry metrics only.
    /// </summary>
    public sealed class IntelligenceProviderOllama : IIntelligenceStreamingProvider, IIntelligenceModelCatalog
    {
        #region Constants

        /// <summary>
        /// The provider key.
        /// </summary>
        public const string PROVIDER_KEY = "ollama";

        /// <summary>
        /// The name shown to people.
        /// </summary>
        public const string DISPLAY_NAME = "Ollama";

        /// <summary>
        /// The server's address when a connection gives none: this machine, by number, since a server that listens on IPv4
        /// only is found under the name <c>localhost</c> after a wait.
        /// </summary>
        public const string DEFAULT_BASE_URL = "http://127.0.0.1:11434";

        /// <summary>
        /// The most output tokens one request may ask for.
        /// </summary>
        public const int MAXIMUM_OUTPUT_TOKENS = 128000;

        /// <summary>
        /// The largest answer read; a larger one is a failure to read it.
        /// </summary>
        public const int MAXIMUM_RESPONSE_BYTES = 16 * 1024 * 1024;

        /// <summary>
        /// How much longer than the connection's timeout an answer is waited for while the model is loaded: as long as the
        /// server itself gives a model to load.
        /// </summary>
        public static readonly TimeSpan MAXIMUM_LOAD_TIME = TimeSpan.FromMinutes(5);

        private const string CHAT = "/api/chat";

        // The addresses of the server's other two APIs, for a connection moved here from the OpenAI-compatible provider.
        private static readonly string[] OTHER_PATHS = ["/v1", "/api"];

        #endregion

        #region Fields

        private readonly IntelligenceConnection m_connection;

        private readonly ILogger m_logger;

        private readonly TransportOllama m_transport;

        private readonly ModelsOllama m_models;

        private readonly string m_server;

        #endregion

        #region Constructors

        /// <summary>
        /// Creates a provider over a connection; the HTTP client is the caller's and is not disposed here.
        /// </summary>
        /// <param name="connection">The connection, copied: later changes to it do not reach this provider.</param>
        /// <param name="keys">Where the key is read, once a request; it may give none. A key is for a proxy before the server.</param>
        /// <param name="client">The HTTP client requests go through. Its own timeout should be infinite.</param>
        /// <param name="logger">Optional safe request metrics.</param>
        /// <exception cref="ArgumentNullException">A required argument is null.</exception>
        public IntelligenceProviderOllama(IntelligenceConnection connection, IIntelligenceKeySource keys, HttpClient client, ILogger? logger = null)
            : this(connection, keys, client, logger, Task.Delay, MAXIMUM_RESPONSE_BYTES)
        {
        }

        internal IntelligenceProviderOllama(IntelligenceConnection connection, IIntelligenceKeySource keys, HttpClient client, ILogger? logger,
            Func<TimeSpan, CancellationToken, Task> delay, int maximumResponseBytes)
        {
            m_connection = (connection ?? throw new ArgumentNullException(nameof(connection))).Clone();
            m_logger = logger ?? NullLogger.Instance;
            m_server = ServerOf(m_connection.BaseUrl);
            m_transport = new TransportOllama(m_connection, keys ?? throw new ArgumentNullException(nameof(keys)),
                client ?? throw new ArgumentNullException(nameof(client)), m_logger, delay ?? throw new ArgumentNullException(nameof(delay)), maximumResponseBytes);
            m_models = new ModelsOllama(m_transport, m_server);
        }

        #endregion

        #region Functions

        private static string ServerOf(string? url)
        {
            var server = (url ?? DEFAULT_BASE_URL).Trim().TrimEnd('/');
            var path = OTHER_PATHS.FirstOrDefault(other => server.EndsWith(other, StringComparison.OrdinalIgnoreCase));
            return path is null ? server : server.Substring(0, server.Length - path.Length).TrimEnd('/');
        }

        // A turn, checked before anything of it is sent; the model it goes to.
        private string Prepare(IntelligenceConversationRequest request)
        {
            if (request is null)
                throw new ArgumentNullException(nameof(request));
            if (IntelligenceConversationCheck.Problem(request, MAXIMUM_OUTPUT_TOKENS) is { } problem)
                throw new ArgumentException($"The conversation is not well formed: {problem}.", nameof(request));
            if (request.Temperature is { } temperature && (!double.IsFinite(temperature) || temperature < 0))
                throw new ArgumentOutOfRangeException(nameof(request), "The temperature must be a finite number of at least 0.");
            if (!string.IsNullOrWhiteSpace(request.AnswerSchema) && request.Tools.Count > 0)
                throw new IntelligenceCapabilityException(request.Label, IntelligenceCapability.StructuredOutputWithTools);
            if (request.ToolChoice?.Kind is IntelligenceToolChoiceKind.Required or IntelligenceToolChoiceKind.Specific)
                throw new IntelligenceCapabilityException(request.Label, IntelligenceCapability.ToolChoice);
            if (request.IsCompaction)
                throw new IntelligenceCapabilityException(request.Label, IntelligenceCapability.Compaction);

            var model = string.IsNullOrWhiteSpace(request.ModelId) ? m_connection.ModelId.Trim() : request.ModelId.Trim();
            if (m_connection.Problem() is null && IntelligenceModelId.IsValid(model))
                return model;

            m_logger.LogWarning("The connection is not usable; no request was sent");
            throw new IntelligenceTransportException(request.Label, IntelligenceTransportErrorCode.NotConfigured);
        }

        // What the server says of the model, held against what the turn needs of it.
        private async Task<ModelOllama> KnownAsync(IntelligenceConversationRequest request, string model, CancellationToken cancellationToken)
        {
            var known = await m_models.KnownAsync(request.Label, model, cancellationToken).ConfigureAwait(false);

            // The host was told that nothing leaves its network: a model the server passes on to another service is not asked.
            if (known.IsRemote && !Descriptor.IsHosted)
            {
                m_logger.LogWarning("The server passes this model's requests on to another service; no request was sent");
                throw new IntelligenceTransportException(request.Label, IntelligenceTransportErrorCode.Rejected);
            }

            var capabilities = known.Capabilities();
            foreach (var needed in Needed(request).Where(needed => capabilities.StateOf(needed) == IntelligenceCapabilityState.Unsupported))
                throw new IntelligenceCapabilityException(request.Label, needed);

            return known;
        }

        private static IEnumerable<IntelligenceCapability> Needed(IntelligenceConversationRequest request)
        {
            yield return IntelligenceCapability.Conversation;
            if (request.Tools.Count > 0 && request.ToolChoice?.Kind != IntelligenceToolChoiceKind.None)
                yield return IntelligenceCapability.ToolCalling;
            if (request.Messages.Any(message => message.Parts.Any(part => part is IntelligenceImagePart)))
                yield return IntelligenceCapability.VisionInput;
            if (request.Messages.Any(message => message.Parts.OfType<IntelligenceToolResultPart>().Any(result => result.Content.Any(part => part is IntelligenceImagePart))))
                yield return IntelligenceCapability.ImageToolResults;
        }

        // Whether the model must be loaded first; null when the server does not say. One that runs elsewhere is not loaded here.
        private async Task<bool?> MustLoadAsync(ModelOllama known, string model, CancellationToken cancellationToken)
        {
            return known.IsRemote ? false : !await m_models.IsLoadedAsync(model, m_connection.ContextTokens, cancellationToken).ConfigureAwait(false);
        }

        private static TimeSpan LoadTime(bool? mustLoad)
        {
            return mustLoad == false ? TimeSpan.Zero : MAXIMUM_LOAD_TIME;
        }

        private static IntelligenceStopKind StopOf(IntelligenceConversationStopKind stop)
        {
            return stop switch
            {
                IntelligenceConversationStopKind.Complete => IntelligenceStopKind.Complete,
                IntelligenceConversationStopKind.OutputLimit => IntelligenceStopKind.OutputLimit,
                _ => IntelligenceStopKind.Incomplete
            };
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

            var response = await ConverseAsync(new IntelligenceConversationRequest
            {
                Label = request.Label, Instructions = request.Instructions, Messages = [IntelligenceMessage.User(request.Content)], AnswerSchema = request.Schema,
                MaximumOutputTokens = request.MaximumOutputTokens, ModelId = request.ModelId, Reasoning = request.Reasoning, Temperature = request.Temperature, Seed = request.Seed
            }, cancellationToken).ConfigureAwait(false);
            return new IntelligenceResponse
            {
                Stop = StopOf(response.Stop), Text = response.Message.Text.Length == 0 ? null : response.Message.Text, ModelId = response.ModelId,
                InputTokens = response.Usage?.InputTokens ?? 0, OutputTokens = response.Usage?.OutputTokens ?? 0
            };
        }

        /// <inheritdoc />
        public string ProviderKey => PROVIDER_KEY;

        /// <summary>
        /// The provider and its connection. What is sent stays in the server's network unless the model's name says it runs
        /// in Ollama's cloud.
        /// </summary>
        public IntelligenceDescriptor Descriptor => new IntelligenceDescriptor
        {
            ProviderKey = PROVIDER_KEY, DisplayName = DISPLAY_NAME, DefaultModelId = m_connection.ModelId,
            IsHosted = IntelligenceAddress.IsHosted(m_server) || ModelOllama.IsCloud(m_connection.ModelId.Trim())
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
                var known = await KnownAsync(request, model, cancellationToken).ConfigureAwait(false);
                var more = LoadTime(await MustLoadAsync(known, model, cancellationToken).ConfigureAwait(false));
                try
                {
                    var text = await m_transport.PostAsync(request.Label, m_server + CHAT, ConversationWireOllama.Body(request, model, known, m_connection, stream: false),
                        cancellationToken, more).ConfigureAwait(false);
                    return ConversationWireOllama.Response(text, request.MaximumOutputTokens, request.Label);
                }
                catch (IntelligenceEnvelopeException exception) when (exception.Label is null && request.Label is not null)
                {
                    throw new IntelligenceEnvelopeException(request.Label);
                }
            }
        }

        /// <summary>
        /// What the connection's model can do: known once the server was asked for it, by <see cref="FindAsync"/> or by a
        /// first request; before, what the server does for any model.
        /// </summary>
        public IntelligenceCapabilities Capabilities => m_models.Known(m_connection.ModelId.Trim())?.Capabilities() ?? ModelOllama.Unknown();

        #endregion

        #region IIntelligenceStreamingProvider

        /// <inheritdoc />
        public async IAsyncEnumerable<IntelligenceStreamEvent> StreamAsync(IntelligenceConversationRequest request, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var model = Prepare(request);
            m_logger.LogInformation("Streamed turn started: model {Model}, {Messages} messages, {Tools} tools", model, request.Messages.Count, request.Tools.Count);

            var known = await KnownAsync(request, model, cancellationToken).ConfigureAwait(false);
            var mustLoad = await MustLoadAsync(known, model, cancellationToken).ConfigureAwait(false);
            var assembler = new IntelligenceStreamAssembler(request.CorrelationId);
            if (mustLoad == true)
                yield return assembler.ModelLoading();

            // Asked again only while no answer began: an answer once begun is never asked twice.
            using var answer = await m_transport.OpenStreamAsync(request.Label, m_server + CHAT, ConversationWireOllama.Body(request, model, known, m_connection, stream: true),
                cancellationToken, LoadTime(mustLoad)).ConfigureAwait(false);
            var stream = await answer.Response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            var reader = new StreamReaderOllama(assembler, request.MaximumOutputTokens);
            await foreach (var item in reader.ReadAsync(stream, answer.Timeout, m_transport.RequestTimeout, m_transport.MaximumResponseBytes, cancellationToken).ConfigureAwait(false))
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
                return IntelligenceModelList.Of(await m_models.ListAsync(cancellationToken).ConfigureAwait(false));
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
            modelId = string.IsNullOrWhiteSpace(modelId) ? m_connection.ModelId : modelId;
            if (m_connection.ServiceProblem() is not null || !IntelligenceModelId.IsValid(modelId))
                return null;

            try
            {
                return await m_models.FindAsync(modelId.Trim(), m_connection.ContextTokens, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is IntelligenceTransportException or IntelligenceEnvelopeException or JsonException or InvalidOperationException or KeyNotFoundException)
            {
                return null;
            }
        }

        #endregion
    }
}
