using System;
using OutWit.Common.Abstract;

namespace OutWit.Shared.Intelligence.Agent.Model
{
    /// <summary>
    /// What the application itself says in a turn no person began: that a long analysis is finished, that a file arrived,
    /// go on. The model reads it as the application's word, not the person's, and Claude gives it the weight of the host's
    /// instructions. So it holds the host's own words only: what came from a file, a page or a tool goes in as the
    /// application's state or a tool's answer, which are data.
    /// </summary>
    public sealed class IntelligenceHostTurn : ModelBase
    {
        #region Constructors

        /// <summary>
        /// Creates a turn.
        /// </summary>
        /// <param name="text">What the application says.</param>
        public IntelligenceHostTurn(string text)
        {
            Text = text ?? string.Empty;
        }

        #endregion

        #region ModelBase

        /// <inheritdoc />
        public override bool Is(ModelBase modelBase, double tolerance = DEFAULT_TOLERANCE)
        {
            return modelBase is IntelligenceHostTurn other && string.Equals(Text, other.Text, StringComparison.Ordinal);
        }

        /// <inheritdoc />
        public override IntelligenceHostTurn Clone()
        {
            return new IntelligenceHostTurn(Text);
        }

        #endregion

        #region Properties

        /// <summary>What the application says.</summary>
        public string Text { get; }

        #endregion
    }
}
