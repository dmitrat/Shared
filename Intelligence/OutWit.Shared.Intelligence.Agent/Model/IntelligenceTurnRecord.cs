using System;
using System.Collections.Generic;
using System.Linq;
using OutWit.Common.Abstract;

namespace OutWit.Shared.Intelligence.Agent.Model
{
    /// <summary>
    /// What a host reviews: the person's question, the model's answer, and what the model read in the turn to give it.
    /// </summary>
    public sealed class IntelligenceTurnRecord : ModelBase
    {
        #region ModelBase

        /// <inheritdoc />
        public override bool Is(ModelBase modelBase, double tolerance = DEFAULT_TOLERANCE)
        {
            return modelBase is IntelligenceTurnRecord other && string.Equals(SessionId, other.SessionId, StringComparison.Ordinal) &&
                   string.Equals(TurnId, other.TurnId, StringComparison.Ordinal) && string.Equals(Question, other.Question, StringComparison.Ordinal) &&
                   string.Equals(Answer, other.Answer, StringComparison.Ordinal) && Ending == other.Ending && IsAskedAgain == other.IsAskedAgain &&
                   Calls.Count == other.Calls.Count && Calls.Zip(other.Calls).All(pair => pair.First.Is(pair.Second, tolerance));
        }

        /// <inheritdoc />
        public override IntelligenceTurnRecord Clone()
        {
            return new IntelligenceTurnRecord
            {
                SessionId = SessionId, TurnId = TurnId, Question = Question, Answer = Answer, Ending = Ending, IsAskedAgain = IsAskedAgain,
                Calls = Calls.Select(call => call.Clone()).ToList()
            };
        }

        #endregion

        #region Properties

        /// <summary>The session.</summary>
        public string SessionId { get; init; } = string.Empty;

        /// <summary>The turn.</summary>
        public string TurnId { get; init; } = string.Empty;

        /// <summary>The words the turn answers: the person's or the application's, and those added while it ran, in order.</summary>
        public string Question { get; init; } = string.Empty;

        /// <summary>The model's answer; what there is of it when the model did not finish it.</summary>
        public string Answer { get; init; } = string.Empty;

        /// <summary>
        /// How the model ended: Completed, or Declined, EmptyAnswer, OutputLimit, CutOff or ContextFull, which fail the turn
        /// unless the host's words take the answer's place.
        /// </summary>
        public IntelligenceTurnEnding Ending { get; init; }

        /// <summary>The tool calls of the turn, in order, those not run included.</summary>
        public IReadOnlyList<IntelligenceTurnCall> Calls { get; init; } = [];

        /// <summary>Whether this is the answer after the model was asked again: it cannot be asked a second time.</summary>
        public bool IsAskedAgain { get; init; }

        #endregion
    }
}
