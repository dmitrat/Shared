using System;
using System.Collections.Generic;
using System.Linq;
using OutWit.Common.Abstract;
using OutWit.Common.Values;

namespace OutWit.Shared.Intelligence.Providers.Model
{
    /// <summary>
    /// An image in a message, as bytes the host holds: a provider never fetches an image from a link.
    /// </summary>
    public sealed class IntelligenceImagePart : IntelligencePart
    {
        #region Constructors

        /// <summary>
        /// Creates the part.
        /// </summary>
        /// <param name="mediaType">The image's media type (<c>image/png</c>).</param>
        /// <param name="data">The image's bytes; copied.</param>
        public IntelligenceImagePart(string mediaType, byte[] data)
        {
            MediaType = mediaType ?? string.Empty;
            Data = (data ?? throw new ArgumentNullException(nameof(data))).ToArray();
        }

        #endregion

        #region ModelBase

        /// <inheritdoc />
        public override bool Is(ModelBase modelBase, double tolerance = DEFAULT_TOLERANCE)
        {
            return modelBase is IntelligenceImagePart other && string.Equals(MediaType, other.MediaType, StringComparison.Ordinal) && Data.SequenceEqual(other.Data);
        }

        /// <inheritdoc />
        public override IntelligenceImagePart Clone()
        {
            return new IntelligenceImagePart(MediaType, Data);
        }

        #endregion

        #region Properties

        /// <summary>
        /// The image's media type.
        /// </summary>
        public string MediaType { get; }

        /// <summary>
        /// The image's bytes.
        /// </summary>
        public byte[] Data { get; }

        #endregion
    }
}
