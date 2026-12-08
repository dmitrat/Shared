using Microsoft.Extensions.Logging;
using OutWit.Shared.Intelligence.Providers.Model;

namespace OutWit.Shared.Intelligence.Providers.Interfaces
{
    /// <summary>
    /// Makes providers of one vendor, one per connection. A plugin registers its factory; a host keeps every
    /// registered factory and picks one by <see cref="ProviderKey"/> for each use, since several providers may be in
    /// use at once (a user picks one per run) and a server may serve many keys (one per job).
    /// </summary>
    public interface IIntelligenceProviderFactory
    {
        /// <summary>
        /// Makes a provider over a connection. Cheap: it opens nothing and validates nothing until a request is
        /// sent, so a host may make one for every request to pick up changed settings.
        /// </summary>
        /// <param name="connection">The base URL (or the vendor's own), the default model, retries and timeout.</param>
        /// <param name="keys">Where the provider reads the key for each request.</param>
        /// <param name="logger">Optional safe request metrics: never a key, never content.</param>
        /// <returns>The provider.</returns>
        /// <exception cref="System.ArgumentNullException"><paramref name="connection"/> or <paramref name="keys"/> is null.</exception>
        IIntelligenceProvider Create(IntelligenceConnection connection, IIntelligenceKeySource keys, ILogger? logger = null);

        /// <summary>
        /// The stable provider key, e.g. <c>"anthropic"</c>, <c>"openai"</c>. Lower case by convention.
        /// </summary>
        string ProviderKey { get; }

        /// <summary>
        /// A name to show people.
        /// </summary>
        string DisplayName { get; }

        /// <summary>
        /// Whether a request needs a key. A server on a lab's own machine (Ollama, LM Studio) may need none.
        /// </summary>
        bool RequiresKey { get; }

        /// <summary>
        /// The base URL used when a connection gives none.
        /// </summary>
        string DefaultBaseUrl { get; }
    }
}
