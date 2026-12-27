using System.Collections.Generic;
using System.Linq;
using OutWit.Shared.Intelligence.Providers.Model;

namespace OutWit.Shared.Intelligence.Agent
{
    /// <summary>
    /// What a session holds of its conversation: the messages, and what of the application's state they told the model.
    /// The messages are only ever added to: a turn works on a copy, and what it leaves takes the session's place whole.
    /// The messages a session was opened with may hold what its model cannot be given (images for one that takes none, a
    /// part this version could not read): the model is told so in its place, the same way in every request, and the
    /// message stays as it is.
    /// </summary>
    internal sealed class IntelligenceAgentHistory
    {
        #region Constants

        private const string IMAGE_NOT_SHOWN = "[image not shown to this model]";

        private const string PART_NOT_READ = "[a part this version of the application could not read]";

        #endregion

        #region Fields

        // The messages before this one came with the session: they may have been said to another model.
        private int m_opened;

        private bool m_isBlind;

        private bool m_isBlindToTools;

        #endregion

        #region Functions

        /// <summary>
        /// The history a session is opened with.
        /// </summary>
        /// <param name="messages">The messages; copied.</param>
        /// <param name="capabilities">What the session's model can do.</param>
        /// <returns>The history.</returns>
        public static IntelligenceAgentHistory Of(IReadOnlyList<IntelligenceMessage> messages, IntelligenceCapabilities capabilities)
        {
            return new IntelligenceAgentHistory
            {
                Messages = messages.Select(message => message.Clone()).ToList(), State = IntelligenceAgentState.Of(messages), m_opened = messages.Count,
                m_isBlind = capabilities.StateOf(IntelligenceCapability.VisionInput) == IntelligenceCapabilityState.Unsupported,
                m_isBlindToTools = capabilities.StateOf(IntelligenceCapability.ImageToolResults) == IntelligenceCapabilityState.Unsupported
            };
        }

        /// <summary>
        /// A copy that shares nothing with this one.
        /// </summary>
        /// <returns>The copy.</returns>
        public IntelligenceAgentHistory Clone()
        {
            return new IntelligenceAgentHistory
            {
                Messages = Messages.Select(message => message.Clone()).ToList(), State = State.Clone(), m_opened = m_opened, m_isBlind = m_isBlind,
                m_isBlindToTools = m_isBlindToTools
            };
        }

        /// <summary>
        /// The messages as the model is told them.
        /// </summary>
        /// <returns>The messages, in order.</returns>
        public List<IntelligenceMessage> Told()
        {
            return Messages.Select((message, index) => index < m_opened ? Told(message) : message).ToList();
        }

        private IntelligenceMessage Told(IntelligenceMessage message)
        {
            var parts = message.Parts.Select(part => part switch
            {
                IntelligenceToolResultPart result when result.Content.Any(item => !IsTold(item, m_isBlind || m_isBlindToTools)) =>
                    new IntelligenceToolResultPart(result.CallId, result.Content.Select(item => Told(item, m_isBlind || m_isBlindToTools)).ToList(), result.IsError),
                _ => Told(part, m_isBlind)
            }).ToList();
            if (parts.Zip(message.Parts).All(pair => ReferenceEquals(pair.First, pair.Second)))
                return message;

            var told = message.Clone();
            told.Parts = parts;
            return told;
        }

        private static IntelligencePart Told(IntelligencePart part, bool isBlind)
        {
            return IsTold(part, isBlind) ? part : new IntelligenceTextPart(part is IntelligenceImagePart ? IMAGE_NOT_SHOWN : PART_NOT_READ);
        }

        private static bool IsTold(IntelligencePart part, bool isBlind)
        {
            return part is not IntelligenceUnreadPart && !(isBlind && part is IntelligenceImagePart);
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
