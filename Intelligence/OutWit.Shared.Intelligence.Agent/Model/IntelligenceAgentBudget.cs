using System;
using OutWit.Common.Abstract;

namespace OutWit.Shared.Intelligence.Agent.Model
{
    /// <summary>
    /// What one turn may spend: model requests, tool calls, calls repeated as they were, time, and the size of what goes
    /// to the model. Engineering defaults for interactive use, to be tuned by each application.
    /// </summary>
    public sealed class IntelligenceAgentBudget : ModelBase
    {
        #region ModelBase

        /// <inheritdoc />
        public override bool Is(ModelBase modelBase, double tolerance = DEFAULT_TOLERANCE)
        {
            return modelBase is IntelligenceAgentBudget other && MaximumModelRounds == other.MaximumModelRounds && MaximumToolCalls == other.MaximumToolCalls &&
                   MaximumIdenticalCalls == other.MaximumIdenticalCalls && TurnTimeout == other.TurnTimeout && MaximumOutputTokens == other.MaximumOutputTokens &&
                   MaximumToolResultCharacters == other.MaximumToolResultCharacters && MaximumContextCharacters == other.MaximumContextCharacters &&
                   MaximumToolResultImages == other.MaximumToolResultImages && MaximumToolResultImageBytes == other.MaximumToolResultImageBytes &&
                   MaximumTurnImages == other.MaximumTurnImages && MaximumTurnImageBytes == other.MaximumTurnImageBytes;
        }

        /// <inheritdoc />
        public override IntelligenceAgentBudget Clone()
        {
            return new IntelligenceAgentBudget
            {
                MaximumModelRounds = MaximumModelRounds, MaximumToolCalls = MaximumToolCalls, MaximumIdenticalCalls = MaximumIdenticalCalls,
                TurnTimeout = TurnTimeout, MaximumOutputTokens = MaximumOutputTokens, MaximumToolResultCharacters = MaximumToolResultCharacters,
                MaximumContextCharacters = MaximumContextCharacters, MaximumToolResultImages = MaximumToolResultImages,
                MaximumToolResultImageBytes = MaximumToolResultImageBytes, MaximumTurnImages = MaximumTurnImages, MaximumTurnImageBytes = MaximumTurnImageBytes
            };
        }

        #endregion

        #region Properties

        /// <summary>The most times a turn asks the model.</summary>
        public int MaximumModelRounds { get; set; } = 8;

        /// <summary>The most tool calls a turn runs.</summary>
        public int MaximumToolCalls { get; set; } = 16;

        /// <summary>The most times one call, with the same arguments, runs in a turn.</summary>
        public int MaximumIdenticalCalls { get; set; } = 2;

        /// <summary>
        /// The longest a turn takes, the model's and the tools' time together; the time a person takes to decide on a call
        /// is theirs and not counted. Zero, a negative time or one longer than the timer can hold (about 49 days) is no limit.
        /// </summary>
        public TimeSpan TurnTimeout { get; set; } = TimeSpan.FromSeconds(120);

        /// <summary>The most output tokens one request asks for.</summary>
        public int MaximumOutputTokens { get; set; } = 4000;

        /// <summary>The most characters of one tool's result that go to the model; more is cut, and the model is told so.</summary>
        public int MaximumToolResultCharacters { get; set; } = 20000;

        /// <summary>
        /// The most characters of the application's state that are told at once, beside the words they are told with.
        /// </summary>
        public int MaximumContextCharacters { get; set; } = 8000;

        /// <summary>The most images of one tool's result that go to the model; of one more it is told the description.</summary>
        public int MaximumToolResultImages { get; set; } = 4;

        /// <summary>The most bytes the images of one tool's result have together.</summary>
        public long MaximumToolResultImageBytes { get; set; } = 4_000_000;

        /// <summary>The most images of tools that go to the model in a turn. They stay in the history, and every later request holds them.</summary>
        public int MaximumTurnImages { get; set; } = 12;

        /// <summary>The most bytes the images of a turn's tools have together.</summary>
        public long MaximumTurnImageBytes { get; set; } = 12_000_000;

        #endregion
    }
}
