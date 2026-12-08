using Microsoft.Extensions.DependencyInjection;
using OutWit.Common.Plugins.Abstractions;
using OutWit.Common.Plugins.Abstractions.Attributes;
using OutWit.Shared.Intelligence.Providers.Interfaces;

namespace OutWit.Shared.Intelligence.Provider.OpenAI
{
    /// <summary>
    /// The OpenAI-compatible provider plugin: registers <see cref="IntelligenceProviderFactoryOpenAI"/> as an
    /// <see cref="IIntelligenceProviderFactory"/>. It reads no settings and no key at registration: a host passes
    /// both with each connection.
    /// </summary>
    [WitPluginManifest("OpenAI-compatible Intelligence Provider", Version = "3.0.0")]
    public sealed class IntelligenceProviderPluginOpenAI : WitPluginBase, IIntelligenceProviderPlugin
    {
        #region IWitPlugin

        /// <summary>
        /// Registers the factory.
        /// </summary>
        /// <param name="services">The host's service collection.</param>
        public override void Initialize(IServiceCollection services)
        {
            services.AddSingleton<IIntelligenceProviderFactory>(new IntelligenceProviderFactoryOpenAI());
        }

        #endregion

        #region IIntelligenceProviderPlugin

        /// <inheritdoc />
        public string Key => IntelligenceProviderOpenAI.PROVIDER_KEY;

        #endregion
    }
}
