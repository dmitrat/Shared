using System;
using OutWit.Common.Abstract;
using OutWit.Common.Values;

namespace OutWit.Shared.Intelligence.Agent.Model
{
    /// <summary>
    /// How a session keeps a long conversation within its model's context: when the next request would not leave room for an
    /// answer, the model sums up the older turns, and is told its summary in their place from then on. The last turns stay
    /// word for word, and the conversation the host keeps stays whole.
    /// </summary>
    public sealed class IntelligenceAgentCompaction : ModelBase
    {
        #region ModelBase

        /// <inheritdoc />
        public override bool Is(ModelBase modelBase, double tolerance = DEFAULT_TOLERANCE)
        {
            return modelBase is IntelligenceAgentCompaction other && AtTokens == other.AtTokens && KeepTurns == other.KeepTurns &&
                   string.Equals(Instructions, other.Instructions, StringComparison.Ordinal);
        }

        /// <inheritdoc />
        public override IntelligenceAgentCompaction Clone()
        {
            return new IntelligenceAgentCompaction { AtTokens = AtTokens, KeepTurns = KeepTurns, Instructions = Instructions };
        }

        #endregion

        #region Properties

        /// <summary>
        /// The tokens of a request past which the older turns are summed up. Null takes what the provider knows of the model's
        /// context, less the room an answer needs; where that is not known either, the turns are summed up only once a request
        /// did not fit. A model whose context is long is paid for by the token: a number of the host's own keeps that in hand.
        /// </summary>
        public int? AtTokens { get; init; }

        /// <summary>
        /// How many of the last turns stay word for word, beside the one that runs: fewer when they alone would take half the room.
        /// </summary>
        public int KeepTurns { get; init; } = 2;

        /// <summary>
        /// What the summary is to keep, in the host's words. They stand in the place of the library's, or the service's own.
        /// </summary>
        public string? Instructions { get; init; }

        #endregion
    }
}
