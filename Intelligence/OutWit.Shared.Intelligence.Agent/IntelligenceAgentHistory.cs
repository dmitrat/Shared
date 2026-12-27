using System.Collections.Generic;
using System.Linq;
using OutWit.Shared.Intelligence.Providers.Model;

namespace OutWit.Shared.Intelligence.Agent
{
    /// <summary>
    /// What a session holds of its conversation: the messages, and what of the application's state they told the model.
    /// The messages are only ever added to: a turn works on a copy, and what it leaves takes the session's place whole.
    /// They may hold what the model cannot be given (images of tools for one that does not see or whose service takes none
    /// there, a part this version could not read): the model is told so in its place, the same way in every request, and
    /// the message stays as it is.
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

        #endregion

        #region Functions

        /// <summary>
        /// The history a session is opened with.
        /// </summary>
        /// <param name="messages">The messages; copied.</param>
        /// <returns>The history.</returns>
        public static IntelligenceAgentHistory Of(IReadOnlyList<IntelligenceMessage> messages)
        {
            return new IntelligenceAgentHistory
            {
                Messages = messages.Select(message => message.Clone()).ToList(), State = IntelligenceAgentState.Of(messages), m_opened = messages.Count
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
                Messages = Messages.Select(message => message.Clone()).ToList(), State = State.Clone(), m_opened = m_opened, IsBlind = IsBlind
            };
        }

        /// <summary>
        /// The messages as the model is told them.
        /// </summary>
        /// <param name="capabilities">What the model can be given.</param>
        /// <returns>The messages, in order.</returns>
        public List<IntelligenceMessage> Told(IntelligenceCapabilities capabilities)
        {
            var isBlind = IsBlind || capabilities.StateOf(IntelligenceCapability.VisionInput) == IntelligenceCapabilityState.Unsupported;
            var goApart = !isBlind && capabilities.StateOf(IntelligenceCapability.ImageToolResults) == IntelligenceCapabilityState.Unsupported;
            var told = new List<IntelligenceMessage>();
            for (var index = 0; index < Messages.Count; index++)
            {
                var message = Messages[index];
                if (message.Role != IntelligenceRole.Tool)
                {
                    // The person's image of this session goes as it is: a model that does not see refuses it, and they are told.
                    told.Add(index < m_opened ? Told(message, isBlind) : message);
                    continue;
                }

                told.Add(Told(message, isBlind || goApart, goApart));
                if (goApart && Apart(message, index > 0 ? Messages[index - 1] : null) is { } images)
                    told.Add(images);
            }

            return told;
        }

        private static IntelligenceMessage Told(IntelligenceMessage message, bool isBlind, bool goApart = false)
        {
            if (message.Parts.All(part => IsTold(part, isBlind)))
                return message;

            var number = 0;
            var told = message.Clone();
            told.Parts = message.Parts.Select(part => part is IntelligenceToolResultPart result
                ? new IntelligenceToolResultPart(result.CallId, result.Content.Select(Item).ToList(), result.IsError)
                : Item(part)).ToList();
            return told;

            IntelligencePart Item(IntelligencePart part)
            {
                return part switch
                {
                    IntelligenceImagePart when goApart => new IntelligenceTextPart($"[image {++number}, in the next message]"),
                    IntelligenceImagePart { Description: { } description } when isBlind => new IntelligenceTextPart($"[image not shown to this model: {description}]"),
                    IntelligenceImagePart when isBlind => new IntelligenceTextPart(IMAGE_NOT_SHOWN),
                    IntelligenceUnreadPart => new IntelligenceTextPart(PART_NOT_READ),
                    _ => part
                };
            }
        }

        // The images of a round's answers for a service that takes none in them: in a message of their own right after, each
        // before the words of what it is, as the models that read images were taught.
        private static IntelligenceMessage? Apart(IntelligenceMessage answers, IntelligenceMessage? calls)
        {
            var parts = new List<IntelligencePart>();
            var number = 0;
            foreach (var result in answers.Parts.OfType<IntelligenceToolResultPart>())
            {
                var name = calls?.ToolCalls.FirstOrDefault(call => call.CallId == result.CallId)?.Name;
                foreach (var image in result.Content.OfType<IntelligenceImagePart>())
                {
                    parts.Add(image);
                    parts.Add(new IntelligenceTextPart($"[image {++number}, from the answer of the tool '{name}'{(image.Description is null ? null : ": " + image.Description)}]\n") { IsContext = true });
                }
            }

            return parts.Count == 0 ? null : new IntelligenceMessage { Id = answers.Id + "-images", Role = IntelligenceRole.User, Parts = parts };
        }

        private static bool IsTold(IntelligencePart part, bool isBlind)
        {
            return part switch
            {
                IntelligenceToolResultPart result => result.Content.All(item => IsTold(item, isBlind)),
                IntelligenceImagePart => !isBlind,
                _ => part is not IntelligenceUnreadPart
            };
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

        /// <summary>
        /// Whether the session found that its model does not see, where the provider could not say.
        /// </summary>
        public bool IsBlind { get; set; }

        #endregion
    }
}
