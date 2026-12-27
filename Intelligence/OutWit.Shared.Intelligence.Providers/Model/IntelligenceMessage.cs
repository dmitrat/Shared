using System;
using System.Collections.Generic;
using System.Linq;
using OutWit.Common.Abstract;
using OutWit.Common.Values;

namespace OutWit.Shared.Intelligence.Providers.Model
{
    /// <summary>
    /// One message of a conversation: who speaks and what, in parts. An assistant's message may carry what its
    /// provider needs back to go on (its thinking with tool calls, for one): opaque, bound to that provider, never read
    /// as instructions and never handed to another provider.
    /// </summary>
    public sealed class IntelligenceMessage : ModelBase
    {
        #region Functions

        /// <summary>
        /// A person's message of text.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <returns>The message.</returns>
        public static IntelligenceMessage User(string text)
        {
            return new IntelligenceMessage { Role = IntelligenceRole.User, Parts = [new IntelligenceTextPart(text)] };
        }

        /// <summary>
        /// The answers of tools to the calls of the message before.
        /// </summary>
        /// <param name="results">The answers.</param>
        /// <returns>The message.</returns>
        public static IntelligenceMessage Tools(params IntelligenceToolResultPart[] results)
        {
            return new IntelligenceMessage { Role = IntelligenceRole.Tool, Parts = results.Cast<IntelligencePart>().ToList() };
        }

        #endregion

        #region ModelBase

        /// <inheritdoc />
        public override bool Is(ModelBase modelBase, double tolerance = DEFAULT_TOLERANCE)
        {
            return modelBase is IntelligenceMessage other && string.Equals(Id, other.Id, StringComparison.Ordinal) && Role == other.Role &&
                   string.Equals(Continuation, other.Continuation, StringComparison.Ordinal) &&
                   string.Equals(ContinuationProvider, other.ContinuationProvider, StringComparison.Ordinal) && IsWithdrawn == other.IsWithdrawn && IsFromHost == other.IsFromHost &&
                   string.Equals(SummaryTo, other.SummaryTo, StringComparison.Ordinal) &&
                   Parts.Count == other.Parts.Count && Parts.Zip(other.Parts).All(pair => pair.First.Is(pair.Second, tolerance));
        }

        /// <inheritdoc />
        public override IntelligenceMessage Clone()
        {
            return new IntelligenceMessage
            {
                Id = Id, Role = Role, Parts = Parts.Select(part => (IntelligencePart)part.Clone()).ToList(),
                Continuation = Continuation, ContinuationProvider = ContinuationProvider, IsWithdrawn = IsWithdrawn, IsFromHost = IsFromHost,
                SummaryTo = SummaryTo
            };
        }

        #endregion

        #region Properties

        /// <summary>
        /// The message's id, stable in its conversation.
        /// </summary>
        public string Id { get; set; } = Guid.NewGuid().ToString("N");

        /// <summary>
        /// Who speaks.
        /// </summary>
        public IntelligenceRole Role { get; set; }

        /// <summary>
        /// What is said, in order.
        /// </summary>
        public IReadOnlyList<IntelligencePart> Parts { get; set; } = [];

        /// <summary>
        /// What the provider that wrote an assistant's message needs back with it; null when nothing.
        /// </summary>
        public string? Continuation { get; set; }

        /// <summary>
        /// The provider the continuation belongs to.
        /// </summary>
        public string? ContinuationProvider { get; set; }

        /// <summary>
        /// Whether the application took the message back: the model said it and still reads it, and a person is not shown it.
        /// </summary>
        public bool IsWithdrawn { get; set; }

        /// <summary>
        /// Whether a message in the person's place is the application's own, which no person said. Its words say so to the model
        /// (a text part that is <see cref="IntelligenceTextPart.IsContext"/>), so a provider that knows nothing of it sends it
        /// right; one whose service has a place for the application's words puts them there.
        /// </summary>
        public bool IsFromHost { get; set; }

        /// <summary>
        /// For a summary: the id of the last message it sums up. The model is told the summary in the place of that message and
        /// all before it; the messages themselves stay in the conversation. Null for every other message.
        /// </summary>
        public string? SummaryTo { get; set; }

        /// <summary>
        /// The tool calls of the message, in order.
        /// </summary>
        public IReadOnlyList<IntelligenceToolCallPart> ToolCalls => Parts.OfType<IntelligenceToolCallPart>().ToList();

        /// <summary>
        /// The message's text parts, joined, the application's state said beside a person's words included; empty when it
        /// has none.
        /// </summary>
        public string Text => string.Concat(Parts.OfType<IntelligenceTextPart>().Select(part => part.Text));

        /// <summary>
        /// What the one who speaks says, for a host that shows the conversation: the text parts, joined, without the
        /// application's state (<see cref="IntelligenceTextPart.IsContext"/>); empty for a message taken back
        /// (<see cref="IsWithdrawn"/>).
        /// </summary>
        public string Words => IsWithdrawn ? string.Empty : string.Concat(Parts.OfType<IntelligenceTextPart>().Where(part => !part.IsContext).Select(part => part.Text));

        #endregion
    }
}
