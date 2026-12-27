using System;
using System.Collections.Generic;
using System.Linq;
using OutWit.Common.Abstract;

namespace OutWit.Shared.Intelligence.Agent.Model
{
    /// <summary>
    /// A question the model puts to the person.
    /// </summary>
    public sealed class IntelligenceQuestion : ModelBase
    {
        #region Constants

        /// <summary>
        /// The tool the model asks with, offered to a session that has a broker of questions.
        /// </summary>
        public const string TOOL_NAME = "ask_person";

        #endregion

        #region ModelBase

        /// <inheritdoc />
        public override bool Is(ModelBase modelBase, double tolerance = DEFAULT_TOLERANCE)
        {
            return modelBase is IntelligenceQuestion other && string.Equals(SessionId, other.SessionId, StringComparison.Ordinal) &&
                   string.Equals(CallId, other.CallId, StringComparison.Ordinal) && string.Equals(Text, other.Text, StringComparison.Ordinal) &&
                   Kind == other.Kind && AllowsOwnWords == other.AllowsOwnWords && Options.Count == other.Options.Count &&
                   Options.Zip(other.Options).All(pair => pair.First.Is(pair.Second, tolerance));
        }

        /// <inheritdoc />
        public override IntelligenceQuestion Clone()
        {
            return new IntelligenceQuestion
            {
                SessionId = SessionId, CallId = CallId, Text = Text, Kind = Kind, Options = Options.Select(option => option.Clone()).ToList(), AllowsOwnWords = AllowsOwnWords
            };
        }

        #endregion

        #region Properties

        /// <summary>The session that asks.</summary>
        public string SessionId { get; set; } = string.Empty;

        /// <summary>The model's id of the call that asks, as the turn's events carry it.</summary>
        public string CallId { get; set; } = string.Empty;

        /// <summary>The question, or what the person is asked to do.</summary>
        public string Text { get; set; } = string.Empty;

        /// <summary>What is asked of the person.</summary>
        public IntelligenceQuestionKind Kind { get; set; }

        /// <summary>
        /// The answers offered, in order. None for a question answered in the person's own words, and for an action that is
        /// done or not.
        /// </summary>
        public IReadOnlyList<IntelligenceQuestionOption> Options { get; set; } = [];

        /// <summary>Whether the person may answer in words of their own, instead of the options or beside them.</summary>
        public bool AllowsOwnWords { get; set; }

        #endregion
    }
}
