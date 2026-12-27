using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using OutWit.Shared.Intelligence.Providers.Exceptions;
using OutWit.Shared.Intelligence.Providers.Model;

namespace OutWit.Shared.Intelligence.Provider.Ollama
{
    /// <summary>
    /// The models of an Ollama server: those installed, those loaded, and what it says of each, asked once a model.
    /// </summary>
    internal sealed class ModelsOllama
    {
        #region Constants

        private const string LIST = "/api/tags";

        private const string LOADED = "/api/ps";

        private const string SHOW = "/api/show";

        private const string LABEL = "models";

        #endregion

        #region Fields

        private readonly TransportOllama m_transport;

        private readonly string m_server;

        private readonly ConcurrentDictionary<string, ModelOllama> m_known = new(StringComparer.OrdinalIgnoreCase);

        #endregion

        #region Constructors

        /// <summary>
        /// Creates the models of a server.
        /// </summary>
        /// <param name="transport">The connection's HTTP.</param>
        /// <param name="server">The server's address.</param>
        public ModelsOllama(TransportOllama transport, string server)
        {
            m_transport = transport;
            m_server = server;
        }

        #endregion

        #region Functions

        /// <summary>
        /// The installed models, by name.
        /// </summary>
        /// <param name="cancellationToken">Cancels the request.</param>
        /// <returns>The models.</returns>
        /// <exception cref="IntelligenceTransportException">The server did not answer.</exception>
        /// <exception cref="JsonException">The answer is no list of models.</exception>
        public async Task<List<IntelligenceModelInfo>> ListAsync(CancellationToken cancellationToken)
        {
            var list = m_transport.GetAsync(LABEL, m_server + LIST, cancellationToken);
            var loaded = LoadedAsync(cancellationToken);
            using var document = JsonDocument.Parse(await list.ConfigureAwait(false));
            var names = await loaded.ConfigureAwait(false);
            var models = new List<IntelligenceModelInfo>();
            foreach (var model in document.RootElement.GetProperty("models").EnumerateArray())
            {
                if ((ConversationWireOllama.String(model, "name") ?? ConversationWireOllama.String(model, "model")) is { Length: > 0 } name)
                    models.Add(Info(name, ModelOllama.Of(model, name), Size(model), names));
            }

            return models.OrderBy(model => model.Id, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>
        /// One model, asked anew.
        /// </summary>
        /// <param name="model">The model's name.</param>
        /// <param name="contextTokens">The context the connection asks for; null when it leaves it to the server.</param>
        /// <param name="cancellationToken">Cancels the request.</param>
        /// <returns>The model.</returns>
        /// <exception cref="IntelligenceTransportException">The server does not have it, or did not answer.</exception>
        public async Task<IntelligenceModelInfo> FindAsync(string model, int? contextTokens, CancellationToken cancellationToken)
        {
            var known = await ShowAsync(LABEL, model, cancellationToken).ConfigureAwait(false);
            var listed = (await ListAsync(cancellationToken).ConfigureAwait(false)).FirstOrDefault(item => ModelOllama.IsSame(item.Id, model));
            var given = contextTokens ?? (await LoadedAsync(cancellationToken).ConfigureAwait(false))?.FirstOrDefault(item => ModelOllama.IsSame(item.Name, model)).Context;
            return new IntelligenceModelInfo
            {
                Id = model, DisplayName = listed?.DisplayName ?? model, ContextTokens = known.ContextTokens, GivenContextTokens = given,
                Capabilities = known.Capabilities(), SizeBytes = listed?.SizeBytes, IsLoaded = listed?.IsLoaded, IsRemote = known.IsRemote || listed?.IsRemote == true
            };
        }

        /// <summary>
        /// What is known of a model: the server is asked the first time.
        /// </summary>
        /// <param name="label">The request's label.</param>
        /// <param name="model">The model's name.</param>
        /// <param name="cancellationToken">Cancels the request.</param>
        /// <returns>What the server says of it.</returns>
        /// <exception cref="IntelligenceTransportException">The server does not have it, or did not answer.</exception>
        /// <exception cref="IntelligenceEnvelopeException">The answer could not be read.</exception>
        public async Task<ModelOllama> KnownAsync(string? label, string model, CancellationToken cancellationToken)
        {
            return Known(model) ?? await ShowAsync(label, model, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// What is known of a model without asking.
        /// </summary>
        /// <param name="model">The model's name.</param>
        /// <returns>What the server said of it; null when it was not asked yet.</returns>
        public ModelOllama? Known(string model)
        {
            return m_known.TryGetValue(model, out var known) ? known : null;
        }

        /// <summary>
        /// Whether the server holds the model in memory, with the context the connection wants.
        /// </summary>
        /// <param name="model">The model's name.</param>
        /// <param name="contextTokens">The context wanted; null for any.</param>
        /// <param name="cancellationToken">Cancels the request.</param>
        /// <returns>Whether it does; null when the server did not say.</returns>
        public async Task<bool?> IsLoadedAsync(string model, int? contextTokens, CancellationToken cancellationToken)
        {
            var loaded = await LoadedAsync(cancellationToken).ConfigureAwait(false);
            return loaded?.Any(item => ModelOllama.IsSame(item.Name, model) && (contextTokens is null || item.Context is null || item.Context == contextTokens));
        }

        private async Task<ModelOllama> ShowAsync(string? label, string model, CancellationToken cancellationToken)
        {
            var text = await m_transport.PostAsync(label, m_server + SHOW, new JsonObject { ["model"] = model }.ToJsonString(), cancellationToken).ConfigureAwait(false);
            try
            {
                using var document = JsonDocument.Parse(text);
                return m_known[model] = ModelOllama.Of(document.RootElement, model);
            }
            catch (Exception exception) when (exception is JsonException or InvalidOperationException)
            {
                throw new IntelligenceEnvelopeException(label);
            }
        }

        // Which models are in memory is told people, and decides how long an answer is waited for: a server that does not say
        // is not a failure.
        private async Task<List<(string Name, int? Context)>?> LoadedAsync(CancellationToken cancellationToken)
        {
            try
            {
                using var document = JsonDocument.Parse(await m_transport.GetAsync(LABEL, m_server + LOADED, cancellationToken).ConfigureAwait(false));
                return document.RootElement.GetProperty("models").EnumerateArray()
                    .Select(model => (ConversationWireOllama.String(model, "name") ?? string.Empty, ConversationWireOllama.Count(model, "context_length"))).ToList();
            }
            catch (Exception exception) when (exception is IntelligenceTransportException or IntelligenceEnvelopeException or JsonException or InvalidOperationException or KeyNotFoundException)
            {
                return null;
            }
        }

        private static IntelligenceModelInfo Info(string name, ModelOllama model, long? size, List<(string Name, int? Context)>? loaded)
        {
            return new IntelligenceModelInfo
            {
                Id = name, DisplayName = name, ContextTokens = model.ContextTokens, Capabilities = model.Capabilities(), SizeBytes = size,
                IsLoaded = loaded?.Any(item => ModelOllama.IsSame(item.Name, name)), IsRemote = model.IsRemote
            };
        }

        private static long? Size(JsonElement model)
        {
            return model.TryGetProperty("size", out var size) && size.ValueKind == JsonValueKind.Number && size.TryGetInt64(out var bytes) && bytes >= 0 ? bytes : null;
        }

        #endregion
    }
}
