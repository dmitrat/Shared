using System;
using System.Collections.Generic;
using System.Linq;
using OutWit.Common.Abstract;
using OutWit.Common.Values;

namespace OutWit.Shared.Intelligence.Providers.Model
{
    /// <summary>
    /// Whether and which tool a model may or must call in its next answer.
    /// </summary>
    public sealed class IntelligenceToolChoice : ModelBase
    {
        #region Constants

        /// <summary>The model decides.</summary>
        public static readonly IntelligenceToolChoice AUTO = new() { Kind = IntelligenceToolChoiceKind.Auto };

        /// <summary>The model calls no tool.</summary>
        public static readonly IntelligenceToolChoice NONE = new() { Kind = IntelligenceToolChoiceKind.None };

        /// <summary>The model calls at least one tool.</summary>
        public static readonly IntelligenceToolChoice REQUIRED = new() { Kind = IntelligenceToolChoiceKind.Required };

        #endregion

        #region Functions

        /// <summary>
        /// The model calls the named tool.
        /// </summary>
        /// <param name="name">The tool's name.</param>
        /// <returns>The choice.</returns>
        public static IntelligenceToolChoice Specific(string name)
        {
            return new IntelligenceToolChoice { Kind = IntelligenceToolChoiceKind.Specific, Name = name ?? string.Empty };
        }

        #endregion

        #region ModelBase

        /// <inheritdoc />
        public override bool Is(ModelBase modelBase, double tolerance = DEFAULT_TOLERANCE)
        {
            return modelBase is IntelligenceToolChoice other && Kind == other.Kind && string.Equals(Name, other.Name, StringComparison.Ordinal);
        }

        /// <inheritdoc />
        public override IntelligenceToolChoice Clone()
        {
            return new IntelligenceToolChoice { Kind = Kind, Name = Name };
        }

        #endregion

        #region Properties

        /// <summary>
        /// Whether and which.
        /// </summary>
        public IntelligenceToolChoiceKind Kind { get; init; }

        /// <summary>
        /// The tool's name, for <see cref="IntelligenceToolChoiceKind.Specific"/>.
        /// </summary>
        public string Name { get; init; } = string.Empty;

        #endregion
    }
}
