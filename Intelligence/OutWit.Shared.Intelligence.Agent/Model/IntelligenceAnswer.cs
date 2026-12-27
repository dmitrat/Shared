using System;
using System.Collections.Generic;
using System.Linq;
using OutWit.Common.Abstract;

namespace OutWit.Shared.Intelligence.Agent.Model
{
    /// <summary>
    /// What the person answered to a question of the model.
    /// </summary>
    public sealed class IntelligenceAnswer : ModelBase
    {
        #region ModelBase

        /// <inheritdoc />
        public override bool Is(ModelBase modelBase, double tolerance = DEFAULT_TOLERANCE)
        {
            return modelBase is IntelligenceAnswer other && OptionIds.SequenceEqual(other.OptionIds, StringComparer.Ordinal) &&
                   string.Equals(Words, other.Words, StringComparison.Ordinal);
        }

        /// <inheritdoc />
        public override IntelligenceAnswer Clone()
        {
            return new IntelligenceAnswer { OptionIds = OptionIds.ToArray(), Words = Words };
        }

        #endregion

        #region Properties

        /// <summary>
        /// The ids of the options chosen: one at most for a question that asks for one. None, without words, is an answer to
        /// an action (it is done) and to a choice of many (none of them); to a choice of one it is no answer.
        /// </summary>
        public IReadOnlyList<string> OptionIds { get; set; } = [];

        /// <summary>The person's own words, where the question allows them; null when they said none.</summary>
        public string? Words { get; set; }

        #endregion
    }
}
