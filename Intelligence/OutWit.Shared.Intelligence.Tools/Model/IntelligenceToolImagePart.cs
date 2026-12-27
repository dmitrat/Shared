using System;
using System.Linq;
using OutWit.Common.Abstract;

namespace OutWit.Shared.Intelligence.Tools.Model
{
    /// <summary>
    /// An image in a tool's answer: a chart, a map, what a page shows. Its description is what a model that
    /// does not see reads in its place, and what a log says of it. The size is chosen before it is made: a history keeps the
    /// image as it is, and a service counts it by its pixels (Claude about one token for 28 × 28 of them).
    /// </summary>
    public sealed class IntelligenceToolImagePart : IntelligenceToolPart
    {
        #region Constructors

        /// <summary>
        /// Creates the part.
        /// </summary>
        /// <param name="data">The image's bytes; copied.</param>
        /// <param name="mediaType">The image's media type (<c>image/png</c>).</param>
        /// <param name="description">What it shows, for whoever cannot see it.</param>
        /// <exception cref="ArgumentNullException"><paramref name="data"/> is null.</exception>
        /// <exception cref="ArgumentException">There are no bytes, no media type or no description.</exception>
        public IntelligenceToolImagePart(byte[] data, string mediaType, string description)
        {
            ArgumentNullException.ThrowIfNull(data);
            if (data.Length == 0)
                throw new ArgumentException("an image has bytes", nameof(data));

            ArgumentException.ThrowIfNullOrWhiteSpace(mediaType);
            ArgumentException.ThrowIfNullOrWhiteSpace(description);
            Data = data.ToArray();
            MediaType = mediaType;
            Description = description;
        }

        #endregion

        #region ModelBase

        /// <inheritdoc />
        public override bool Is(ModelBase modelBase, double tolerance = DEFAULT_TOLERANCE)
        {
            return modelBase is IntelligenceToolImagePart other && string.Equals(MediaType, other.MediaType, StringComparison.Ordinal) &&
                   string.Equals(Description, other.Description, StringComparison.Ordinal) && Data.AsSpan().SequenceEqual(other.Data);
        }

        /// <inheritdoc />
        public override IntelligenceToolImagePart Clone()
        {
            return new IntelligenceToolImagePart(Data, MediaType, Description);
        }

        #endregion

        #region Properties

        /// <summary>
        /// The image's bytes.
        /// </summary>
        public byte[] Data { get; }

        /// <summary>
        /// The image's media type.
        /// </summary>
        public string MediaType { get; }

        /// <summary>
        /// What the image shows.
        /// </summary>
        public string Description { get; }

        #endregion
    }
}
