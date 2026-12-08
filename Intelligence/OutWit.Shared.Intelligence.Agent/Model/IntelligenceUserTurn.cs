using System;
using System.Collections.Generic;
using System.Linq;
using OutWit.Common.Abstract;
using OutWit.Shared.Intelligence.Providers.Model;

namespace OutWit.Shared.Intelligence.Agent.Model
{
    /// <summary>
    /// What the person says in a turn: text, and images the host holds.
    /// </summary>
    public sealed class IntelligenceUserTurn : ModelBase
    {
        #region Constructors

        /// <summary>
        /// Creates a turn.
        /// </summary>
        /// <param name="text">What the person says.</param>
        public IntelligenceUserTurn(string text)
        {
            Text = text ?? string.Empty;
        }

        #endregion

        #region ModelBase

        /// <inheritdoc />
        public override bool Is(ModelBase modelBase, double tolerance = DEFAULT_TOLERANCE)
        {
            return modelBase is IntelligenceUserTurn other && string.Equals(Text, other.Text, StringComparison.Ordinal) &&
                   Images.Count == other.Images.Count && Images.Zip(other.Images).All(pair => pair.First.Is(pair.Second, tolerance));
        }

        /// <inheritdoc />
        public override IntelligenceUserTurn Clone()
        {
            return new IntelligenceUserTurn(Text) { Images = Images.Select(image => image.Clone()).ToArray() };
        }

        #endregion

        #region Properties

        /// <summary>What the person says.</summary>
        public string Text { get; }

        /// <summary>Images the person adds.</summary>
        public IReadOnlyList<IntelligenceImagePart> Images { get; init; } = [];

        #endregion
    }
}
