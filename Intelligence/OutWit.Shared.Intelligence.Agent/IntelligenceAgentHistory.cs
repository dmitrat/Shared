using System;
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
    /// the message stays as it is. When it grows too long the older messages are told as a summary, itself a message added
    /// at the end; the messages stay.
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

        // What the service counted of a request and its answer, and how many messages that was.
        private int? m_measured;

        private int m_measuredAt;

        #endregion

        #region Functions

        /// <summary>
        /// The history a session is opened with.
        /// </summary>
        /// <param name="messages">The messages; copied.</param>
        /// <returns>The history.</returns>
        public static IntelligenceAgentHistory Of(IReadOnlyList<IntelligenceMessage> messages)
        {
            var history = new IntelligenceAgentHistory
            {
                Messages = messages.Select(message => message.Clone()).ToList(), m_opened = messages.Count
            };
            history.State = IntelligenceAgentState.Of(history.Read());
            return history;
        }

        /// <summary>
        /// A copy that shares nothing with this one.
        /// </summary>
        /// <returns>The copy.</returns>
        public IntelligenceAgentHistory Clone()
        {
            return new IntelligenceAgentHistory
            {
                Messages = Messages.Select(message => message.Clone()).ToList(), State = State.Clone(), m_opened = m_opened, IsBlind = IsBlind,
                m_measured = m_measured, m_measuredAt = m_measuredAt
            };
        }

        /// <summary>
        /// The messages as the model is told them.
        /// </summary>
        /// <param name="capabilities">What the model can be given.</param>
        /// <param name="until">The message to stop before; null tells them all.</param>
        /// <returns>The messages, in order: from the last summary, where there is one.</returns>
        public List<IntelligenceMessage> Told(IntelligenceCapabilities capabilities, int? until = null)
        {
            var isBlind = IsBlind || capabilities.StateOf(IntelligenceCapability.VisionInput) == IntelligenceCapabilityState.Unsupported;
            var goApart = !isBlind && capabilities.StateOf(IntelligenceCapability.ImageToolResults) == IntelligenceCapabilityState.Unsupported;
            var told = new List<IntelligenceMessage>();
            foreach (var index in Read(until ?? Messages.Count))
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

        /// <summary>
        /// Keeps what the service counted: the messages so far, with all that goes beside them.
        /// </summary>
        /// <param name="usage">The tokens of the last request and its answer; null when it did not say.</param>
        public void Measured(IntelligenceUsage? usage)
        {
            if (usage?.InputTokens is not { } input)
                return;

            m_measured = input + (usage.OutputTokens ?? 0);
            m_measuredAt = Messages.Count;
        }

        /// <summary>
        /// The tokens a request of the messages takes: what the service counted, and a guess of what came after.
        /// </summary>
        /// <param name="beside">A guess of what goes beside the messages, for a conversation not counted yet.</param>
        /// <returns>The tokens.</returns>
        public int TokensWith(int beside)
        {
            return m_measured is { } measured
                ? measured + Read(Messages.Count).Where(index => index >= m_measuredAt).Sum(index => IntelligenceAgentSize.Of(Messages[index]))
                : beside + Read().Sum(IntelligenceAgentSize.Of);
        }

        /// <summary>
        /// The tokens of what a summary would stand for: a guess.
        /// </summary>
        /// <param name="cut">The first message that stays.</param>
        /// <returns>The tokens.</returns>
        public int Tokens(int cut)
        {
            return Read(cut).Sum(index => IntelligenceAgentSize.Of(Messages[index]));
        }

        /// <summary>
        /// Whether there are turns that can be summed up.
        /// </summary>
        /// <param name="turn">Where the turn that runs begins.</param>
        /// <returns>True when there are.</returns>
        public bool HasCut(int turn)
        {
            return Cuts(turn).Count > 0;
        }

        /// <summary>
        /// Where the turns that stay word for word begin.
        /// </summary>
        /// <param name="turn">Where the turn that runs begins.</param>
        /// <param name="keepTurns">How many turns before it stay.</param>
        /// <param name="keepTokens">The most tokens they may take.</param>
        /// <param name="worth">The least tokens that are to be summed up: fewer turns stay rather than a summary of nothing.</param>
        /// <returns>The first message that stays; all before it are to be summed up.</returns>
        public int Cut(int turn, int keepTurns, int keepTokens, int worth)
        {
            var cuts = Cuts(turn);
            var first = Math.Max(cuts.Count - 1 - keepTurns, 0);
            while (first < cuts.Count - 1 && (Tokens(cuts[first]) < worth || Messages.Skip(cuts[first]).Take(turn - cuts[first]).Sum(IntelligenceAgentSize.Of) > keepTokens))
                first++;

            return cuts[first];
        }

        /// <summary>
        /// Where to stop instead when all before a cut is too long to be summed up at once.
        /// </summary>
        /// <param name="turn">Where the turn that runs begins.</param>
        /// <param name="cut">The cut that was too far.</param>
        /// <returns>The last cut with no more than half of it, or the first there is; null when none is before it.</returns>
        public int? Earlier(int turn, int cut)
        {
            var before = Cuts(turn).Where(place => place < cut).ToList();
            var half = Tokens(cut) / 2;
            return before.Count == 0 ? null : before.LastOrDefault(place => Tokens(place) <= half, before[0]);
        }

        /// <summary>
        /// Puts a summary into the place of the messages before a cut: from now on the model is told it, and what follows them.
        /// </summary>
        /// <param name="cut">The first message that stays.</param>
        /// <param name="summary">The summary, added at the end of the history as anything else is.</param>
        public void SumUp(int cut, IntelligenceMessage summary)
        {
            summary.SummaryTo = Messages.Take(cut).Last(message => message.SummaryTo is null).Id;
            Messages.Add(summary);
            Reread();
        }

        /// <summary>
        /// Takes back what a turn the model never answered added; a summary made for it stays.
        /// </summary>
        /// <param name="before">How many messages there were before the turn.</param>
        public void TakeBack(int before)
        {
            var summaries = Messages.Skip(before).Where(message => message.SummaryTo is not null).ToList();
            Messages.RemoveRange(before, Messages.Count - before);
            if (summaries.Count == 0)
                return;

            Messages.AddRange(summaries);
            Reread();
        }

        // The places a turn begins, at which what is before can be summed up: a person's words, or the application's, after
        // the model's answer; and the turn that runs, whatever came before it. A summary alone is not summed up.
        private List<int> Cuts(int turn)
        {
            var read = Read(turn).Where(index => Messages[index].SummaryTo is null).ToList();
            var cuts = read.Skip(1).Where((index, place) => Messages[read[place]] is { Role: IntelligenceRole.Assistant, ToolCalls.Count: 0 } && Messages[index] is { Role: IntelligenceRole.User } message &&
                message.Parts.Any(part => part is IntelligenceImagePart or IntelligenceTextPart { IsContext: false })).ToList();
            if (read.Count > 0)
                cuts.Add(turn);

            return cuts;
        }

        // The messages the model reads: the last summary first, then all that came after what it sums up. A history whose host
        // no longer keeps what was summed up has only the rest.
        private IEnumerable<int> Read(int until)
        {
            var summary = Messages.FindLastIndex(message => message.SummaryTo is not null);
            if (summary < 0)
                return Enumerable.Range(0, until);

            var from = Messages.FindIndex(message => message.Id == Messages[summary].SummaryTo) + 1;
            return Enumerable.Range(from, Math.Max(until - from, 0)).Where(index => Messages[index].SummaryTo is null).Prepend(summary);
        }

        private List<IntelligenceMessage> Read()
        {
            return Read(Messages.Count).Select(index => Messages[index]).ToList();
        }

        // After a summary the state said before it is said no more, and what was counted no longer holds.
        private void Reread()
        {
            State = IntelligenceAgentState.Of(Read());
            m_measured = null;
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
        /// The messages, in order, the summed up included.
        /// </summary>
        public List<IntelligenceMessage> Messages { get; init; } = [];

        /// <summary>
        /// What the model was told of the application's state in them.
        /// </summary>
        public IntelligenceAgentState State { get; private set; } = new();

        /// <summary>
        /// Whether the session found that its model does not see, where the provider could not say.
        /// </summary>
        public bool IsBlind { get; set; }

        #endregion
    }
}
