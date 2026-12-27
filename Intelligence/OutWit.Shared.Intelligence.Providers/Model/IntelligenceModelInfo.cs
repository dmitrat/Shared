using System;
using OutWit.Common.Abstract;
using OutWit.Common.Values;

namespace OutWit.Shared.Intelligence.Providers.Model
{
    /// <summary>
    /// A model a service offers, with what the service says of it: what it does not say is null, or
    /// <see cref="IntelligenceCapabilityState.Unknown"/>.
    /// </summary>
    public sealed class IntelligenceModelInfo : ModelBase
    {
        #region ModelBase

        /// <inheritdoc />
        public override bool Is(ModelBase modelBase, double tolerance = DEFAULT_TOLERANCE)
        {
            return modelBase is IntelligenceModelInfo other && string.Equals(Id, other.Id, StringComparison.Ordinal) &&
                   string.Equals(DisplayName, other.DisplayName, StringComparison.Ordinal) && ContextTokens == other.ContextTokens && GivenContextTokens == other.GivenContextTokens &&
                   MaximumOutputTokens == other.MaximumOutputTokens && Capabilities.Is(other.Capabilities, tolerance) && SizeBytes == other.SizeBytes &&
                   IsLoaded == other.IsLoaded && IsRemote == other.IsRemote;
        }

        /// <inheritdoc />
        public override IntelligenceModelInfo Clone()
        {
            return new IntelligenceModelInfo
            {
                Id = Id, DisplayName = DisplayName, ContextTokens = ContextTokens, GivenContextTokens = GivenContextTokens, MaximumOutputTokens = MaximumOutputTokens,
                Capabilities = Capabilities.Clone(), SizeBytes = SizeBytes, IsLoaded = IsLoaded, IsRemote = IsRemote
            };
        }

        #endregion

        #region Properties

        /// <summary>
        /// The model's id, as a request names it.
        /// </summary>
        public string Id { get; init; } = string.Empty;

        /// <summary>
        /// A name to show people; the id when the service gives none.
        /// </summary>
        public string DisplayName { get; init; } = string.Empty;

        /// <summary>
        /// The most tokens the model takes; a server that loads its models itself may load it with fewer
        /// (<see cref="IntelligenceConnection.ContextTokens"/>).
        /// </summary>
        public int? ContextTokens { get; init; }

        /// <summary>
        /// The most tokens a request over this connection gets, where a server loads its models itself: what the connection asks
        /// for, or what the model is loaded with now. Null when nothing says so.
        /// </summary>
        public int? GivenContextTokens { get; init; }

        /// <summary>
        /// The most tokens an answer may have.
        /// </summary>
        public int? MaximumOutputTokens { get; init; }

        /// <summary>
        /// What the model can do.
        /// </summary>
        public IntelligenceCapabilities Capabilities { get; init; } = new();

        /// <summary>
        /// The model's size on its server, for a server people run themselves.
        /// </summary>
        public long? SizeBytes { get; init; }

        /// <summary>
        /// Whether the server holds the model in memory now: the first answer of one it does not comes late.
        /// </summary>
        public bool? IsLoaded { get; init; }

        /// <summary>
        /// Whether the server passes the model's requests on to another service: what is sent to such a model leaves the
        /// server, wherever the server stands. Null when the service does not say.
        /// </summary>
        public bool? IsRemote { get; init; }

        #endregion
    }
}
