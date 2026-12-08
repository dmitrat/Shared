using System;
using System.Net.Http;
using System.Threading;
using Microsoft.Extensions.Logging;
using OutWit.Shared.Intelligence.Providers.Interfaces;
using OutWit.Shared.Intelligence.Providers.Model;

namespace OutWit.Shared.Intelligence.Provider.OpenAI
{
    /// <summary>
    /// Makes OpenAI-compatible providers, one per connection, over one HTTP client shared by all of them.
    /// </summary>
    public sealed class IntelligenceProviderFactoryOpenAI : IIntelligenceProviderFactory
    {
        #region Fields

        private readonly HttpClient m_client;

        #endregion

        #region Constructors

        /// <summary>
        /// Creates a factory with an HTTP client of its own, for the process's lifetime.
        /// </summary>
        public IntelligenceProviderFactoryOpenAI()
            : this(new HttpClient { Timeout = Timeout.InfiniteTimeSpan })
        {
        }

        /// <summary>
        /// Creates a factory over the caller's HTTP client. Its timeout should be infinite: each connection's own
        /// timeout applies.
        /// </summary>
        /// <param name="client">The HTTP client every provider goes through.</param>
        /// <exception cref="ArgumentNullException"><paramref name="client"/> is null.</exception>
        public IntelligenceProviderFactoryOpenAI(HttpClient client)
        {
            m_client = client ?? throw new ArgumentNullException(nameof(client));
        }

        #endregion

        #region IIntelligenceProviderFactory

        /// <inheritdoc />
        public IIntelligenceProvider Create(IntelligenceConnection connection, IIntelligenceKeySource keys, ILogger? logger = null)
        {
            return new IntelligenceProviderOpenAI(connection, keys, m_client, logger);
        }

        /// <inheritdoc />
        public string ProviderKey => IntelligenceProviderOpenAI.PROVIDER_KEY;

        /// <inheritdoc />
        public string DisplayName => IntelligenceProviderOpenAI.DISPLAY_NAME;

        /// <inheritdoc />
        public bool RequiresKey => false;

        /// <inheritdoc />
        public string DefaultBaseUrl => IntelligenceProviderOpenAI.DEFAULT_BASE_URL;

        #endregion
    }
}
