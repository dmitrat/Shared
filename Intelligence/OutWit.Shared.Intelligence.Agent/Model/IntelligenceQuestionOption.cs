using System;
using OutWit.Common.Abstract;

namespace OutWit.Shared.Intelligence.Agent.Model
{
    /// <summary>
    /// One of the answers a question offers.
    /// </summary>
    public sealed class IntelligenceQuestionOption : ModelBase
    {
        #region ModelBase

        /// <inheritdoc />
        public override bool Is(ModelBase modelBase, double tolerance = DEFAULT_TOLERANCE)
        {
            return modelBase is IntelligenceQuestionOption other && string.Equals(Id, other.Id, StringComparison.Ordinal) &&
                   string.Equals(Label, other.Label, StringComparison.Ordinal) && string.Equals(Description, other.Description, StringComparison.Ordinal);
        }

        /// <inheritdoc />
        public override IntelligenceQuestionOption Clone()
        {
            return new IntelligenceQuestionOption { Id = Id, Label = Label, Description = Description };
        }

        #endregion

        #region Properties

        /// <summary>The option's id, the model's own, unique in its question.</summary>
        public string Id { get; set; } = string.Empty;

        /// <summary>The words on it.</summary>
        public string Label { get; set; } = string.Empty;

        /// <summary>What it means; null when the label says enough.</summary>
        public string? Description { get; set; }

        #endregion
    }
}
