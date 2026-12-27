using System;
using System.Collections.Generic;
using System.Linq;
using OutWit.Common.Abstract;
using OutWit.Common.Values;

namespace OutWit.Shared.Intelligence.Providers.Model
{
    /// <summary>
    /// A model's answer to one turn: its message (text, tool calls, and what its provider needs back), why it stopped,
    /// the model that answered and the tokens spent. Tool calls are not a final answer: the host runs them, adds their
    /// answers and asks again.
    /// </summary>
    public sealed class IntelligenceConversationResponse : ModelBase
    {
        #region ModelBase

        /// <inheritdoc />
        public override bool Is(ModelBase modelBase, double tolerance = DEFAULT_TOLERANCE)
        {
            return modelBase is IntelligenceConversationResponse other && Message.Is(other.Message, tolerance) && Stop == other.Stop &&
                   string.Equals(ModelId, other.ModelId, StringComparison.Ordinal) && Usage.Is(other.Usage) && IsContinuationDropped == other.IsContinuationDropped;
        }

        /// <inheritdoc />
        public override IntelligenceConversationResponse Clone()
        {
            return new IntelligenceConversationResponse
            {
                Message = Message.Clone(), Stop = Stop, ModelId = ModelId, Usage = Usage.Clone(), IsContinuationDropped = IsContinuationDropped
            };
        }

        #endregion

        #region Properties

        /// <summary>The model's message.</summary>
        public IntelligenceMessage Message { get; set; } = new() { Role = IntelligenceRole.Assistant };

        /// <summary>Why the model stopped.</summary>
        public IntelligenceConversationStopKind Stop { get; set; }

        /// <summary>The model the service says answered.</summary>
        public string ModelId { get; set; } = string.Empty;

        /// <summary>The tokens spent.</summary>
        public IntelligenceUsage Usage { get; set; } = new();

        /// <summary>
        /// Whether the service would not take back what the history's messages carried for it
        /// (<see cref="IntelligenceMessage.Continuation"/>), and answered without some of it. A host that keeps the
        /// history lets go of the continuations of the messages it sent, or every later request meets the same refusal first.
        /// </summary>
        public bool IsContinuationDropped { get; set; }

        #endregion
    }
}
