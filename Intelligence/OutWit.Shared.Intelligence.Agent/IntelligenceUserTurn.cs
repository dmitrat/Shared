using System;
using System.Collections.Generic;
using OutWit.Common.Abstract;
using OutWit.Shared.Intelligence.Providers;
using OutWit.Shared.Intelligence.Tools;

namespace OutWit.Shared.Intelligence.Agent
{
    /// <summary>
    /// What the person says in a turn: text, and images the host holds.
    /// </summary>
    public sealed class IntelligenceUserTurn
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

        #region Properties

        /// <summary>What the person says.</summary>
        public string Text { get; }

        /// <summary>Images the person adds.</summary>
        public IReadOnlyList<IntelligenceImagePart> Images { get; init; } = [];

        #endregion
    }
}
