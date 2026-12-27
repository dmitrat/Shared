using OutWit.Common.Abstract;
using OutWit.Common.Values;

namespace OutWit.Shared.Intelligence.Providers.Model
{
    /// <summary>
    /// What a provider is, for people and logs.
    /// </summary>
    public sealed class IntelligenceDescriptor : ModelBase
    {
        #region ModelBase

        /// <inheritdoc />
        public override bool Is(ModelBase modelBase, double tolerance = DEFAULT_TOLERANCE)
        {
            return modelBase is IntelligenceDescriptor other && ProviderKey.Is(other.ProviderKey) &&
                   DisplayName.Is(other.DisplayName) && DefaultModelId.Is(other.DefaultModelId) && IsHosted == other.IsHosted;
        }

        /// <inheritdoc />
        public override IntelligenceDescriptor Clone()
        {
            return new IntelligenceDescriptor { ProviderKey = ProviderKey, DisplayName = DisplayName, DefaultModelId = DefaultModelId, IsHosted = IsHosted };
        }

        #endregion

        #region Properties

        /// <summary>
        /// The stable provider key.
        /// </summary>
        public string ProviderKey { get; set; } = string.Empty;

        /// <summary>
        /// A name to show people.
        /// </summary>
        public string DisplayName { get; set; } = string.Empty;

        /// <summary>
        /// The connection's default model, or empty when it has none.
        /// </summary>
        public string DefaultModelId { get; set; } = string.Empty;

        /// <summary>
        /// Whether what is sent to the provider's service leaves this machine and its network, as far as the connection's
        /// address tells: true when that is not known to be otherwise.
        /// </summary>
        public bool IsHosted { get; set; } = true;

        #endregion
    }
}
