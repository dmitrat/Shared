using OutWit.Common.Plugins.Abstractions.Interfaces;

namespace OutWit.Shared.Intelligence.Providers.Interfaces
{
    /// <summary>
    /// Plugin contract for a language-model provider: a thin marker over <see cref="IWitPlugin"/> that lets a host
    /// scan a plugin folder for vendors without coupling to any vendor SDK. Its <see cref="IWitPlugin.Initialize"/>
    /// registers the vendor's <see cref="IIntelligenceProviderFactory"/> in DI.
    /// </summary>
    /// <remarks>
    /// Unlike the email or storage plugins, every loaded intelligence plugin registers its factory: a host serves
    /// several vendors at once and chooses one by <see cref="Key"/> for each use, not once by configuration.
    /// </remarks>
    public interface IIntelligenceProviderPlugin : IWitPlugin
    {
        /// <summary>
        /// The provider key of the factory this plugin registers, e.g. <c>"anthropic"</c>.
        /// </summary>
        string Key { get; }
    }
}
