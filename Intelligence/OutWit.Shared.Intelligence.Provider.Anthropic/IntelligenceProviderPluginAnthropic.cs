using Microsoft.Extensions.DependencyInjection;
using OutWit.Common.Plugins.Abstractions;
using OutWit.Common.Plugins.Abstractions.Attributes;
using OutWit.Shared.Intelligence.Providers.Interfaces;

namespace OutWit.Shared.Intelligence.Provider.Anthropic
{
    /// <summary>
    /// The Claude provider plugin: registers <see cref="IntelligenceProviderFactoryAnthropic"/> as an
    /// <see cref="IIntelligenceProviderFactory"/>. It reads no settings and no key at registration: a host passes
    /// both with each connection.
    /// </summary>
    [WitPluginManifest("Claude Intelligence Provider", Version = "3.0.0")]
    public sealed class IntelligenceProviderPluginAnthropic : WitPluginBase, IIntelligenceProviderPlugin
    {
        #region IWitPlugin

        /// <summary>
        /// Registers the factory.
        /// </summary>
        /// <param name="services">The host's service collection.</param>
        public override void Initialize(IServiceCollection services)
        {
            services.AddSingleton<IIntelligenceProviderFactory>(new IntelligenceProviderFactoryAnthropic());
        }

        #endregion

        #region IIntelligenceProviderPlugin

        /// <inheritdoc />
        public string Key => IntelligenceProviderAnthropic.PROVIDER_KEY;

        #endregion
    }
}
