using System;
using System.Net.Http;
using System.Threading;
using Microsoft.Extensions.Logging;
using OutWit.Shared.Intelligence.Providers.Interfaces;
using OutWit.Shared.Intelligence.Providers.Model;

namespace OutWit.Shared.Intelligence.Provider.Anthropic
{
    /// <summary>
    /// Makes Claude providers, one per connection, over one HTTP client shared by all of them.
    /// </summary>
    public sealed class IntelligenceProviderFactoryAnthropic : IIntelligenceProviderFactory
    {
        #region Fields

        private readonly HttpClient m_client;

        #endregion

        #region Constructors

        /// <summary>
        /// Creates a factory with an HTTP client of its own, for the process's lifetime.
        /// </summary>
        public IntelligenceProviderFactoryAnthropic()
            : this(new HttpClient { Timeout = Timeout.InfiniteTimeSpan })
        {
        }

        /// <summary>
        /// Creates a factory over the caller's HTTP client. Its timeout should be infinite: each connection's own
        /// timeout applies.
        /// </summary>
        /// <param name="client">The HTTP client every provider goes through.</param>
        /// <exception cref="ArgumentNullException"><paramref name="client"/> is null.</exception>
        public IntelligenceProviderFactoryAnthropic(HttpClient client)
        {
            m_client = client ?? throw new ArgumentNullException(nameof(client));
        }

        #endregion

        #region IIntelligenceProviderFactory

        /// <inheritdoc />
        public IIntelligenceProvider Create(IntelligenceConnection connection, IIntelligenceKeySource keys, ILogger? logger = null)
        {
            return new IntelligenceProviderAnthropic(connection, keys, m_client, logger);
        }

        /// <inheritdoc />
        public string ProviderKey => IntelligenceProviderAnthropic.PROVIDER_KEY;

        /// <inheritdoc />
        public string DisplayName => IntelligenceProviderAnthropic.DISPLAY_NAME;

        /// <inheritdoc />
        public bool RequiresKey => true;

        /// <inheritdoc />
        public string DefaultBaseUrl => IntelligenceProviderAnthropic.DEFAULT_BASE_URL;

        #endregion
    }
}
