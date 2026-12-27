using System;
using OutWit.Common.Abstract;

namespace OutWit.Shared.Intelligence.Providers.Model
{
    /// <summary>
    /// A part of a kept message this version could not read: one a later version wrote, or an image whose bytes are no
    /// longer where they were kept. It stays in its place and is written back as it was read, so nothing of a history is
    /// lost by opening it with an older version. No provider sends it: whoever goes on with the history says something
    /// in its place.
    /// </summary>
    public sealed class IntelligenceUnreadPart : IntelligencePart
    {
        #region Constructors

        /// <summary>
        /// Creates the part.
        /// </summary>
        /// <param name="kind">What the part says it is; empty when it does not say.</param>
        /// <param name="json">The part as it was read, a JSON object as text.</param>
        public IntelligenceUnreadPart(string kind, string json)
        {
            Kind = kind ?? string.Empty;
            Json = json ?? throw new ArgumentNullException(nameof(json));
        }

        #endregion

        #region ModelBase

        /// <inheritdoc />
        public override bool Is(ModelBase modelBase, double tolerance = DEFAULT_TOLERANCE)
        {
            return modelBase is IntelligenceUnreadPart other && string.Equals(Kind, other.Kind, StringComparison.Ordinal) &&
                   string.Equals(Json, other.Json, StringComparison.Ordinal);
        }

        /// <inheritdoc />
        public override IntelligenceUnreadPart Clone()
        {
            return new IntelligenceUnreadPart(Kind, Json);
        }

        #endregion

        #region Properties

        /// <summary>
        /// What the part says it is.
        /// </summary>
        public string Kind { get; }

        /// <summary>
        /// The part as it was read.
        /// </summary>
        public string Json { get; }

        #endregion
    }
}
