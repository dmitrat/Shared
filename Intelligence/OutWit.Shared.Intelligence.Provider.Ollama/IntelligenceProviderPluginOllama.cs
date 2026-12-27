using Microsoft.Extensions.DependencyInjection;
using OutWit.Common.Plugins.Abstractions;
using OutWit.Common.Plugins.Abstractions.Attributes;
using OutWit.Shared.Intelligence.Providers.Interfaces;

namespace OutWit.Shared.Intelligence.Provider.Ollama
{
    /// <summary>
    /// The Ollama provider plugin: registers <see cref="IntelligenceProviderFactoryOllama"/> as an
    /// <see cref="IIntelligenceProviderFactory"/>. It reads no settings and no key at registration: a host passes
    /// both with each connection.
    /// </summary>
    [WitPluginManifest("Ollama Intelligence Provider", Version = "3.3.0")]
    public sealed class IntelligenceProviderPluginOllama : WitPluginBase, IIntelligenceProviderPlugin
    {
        #region IWitPlugin

        /// <summary>
        /// Registers the factory.
        /// </summary>
        /// <param name="services">The host's service collection.</param>
        public override void Initialize(IServiceCollection services)
        {
            services.AddSingleton<IIntelligenceProviderFactory>(new IntelligenceProviderFactoryOllama());
        }

        #endregion

        #region IIntelligenceProviderPlugin

        /// <inheritdoc />
        public string Key => IntelligenceProviderOllama.PROVIDER_KEY;

        #endregion
    }
}
