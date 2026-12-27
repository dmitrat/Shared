using System.Collections.Generic;
using System.Linq;
using OutWit.Shared.Intelligence.Providers.Model;

namespace OutWit.Shared.Intelligence.Agent
{
    /// <summary>
    /// What a session holds of its conversation: the messages, and what of the application's state they told the model.
    /// The messages are only ever added to: a turn works on a copy, and what it leaves takes the session's place whole.
    /// </summary>
    internal sealed class IntelligenceAgentHistory
    {
        #region Functions

        /// <summary>
        /// A copy that shares nothing with this one.
        /// </summary>
        /// <returns>The copy.</returns>
        public IntelligenceAgentHistory Clone()
        {
            return new IntelligenceAgentHistory { Messages = Messages.Select(message => message.Clone()).ToList(), State = State.Clone() };
        }

        #endregion

        #region Properties

        /// <summary>
        /// The messages, in order.
        /// </summary>
        public List<IntelligenceMessage> Messages { get; init; } = [];

        /// <summary>
        /// What the model was told of the application's state in them.
        /// </summary>
        public IntelligenceAgentState State { get; init; } = new();

        #endregion
    }
}
