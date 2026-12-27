using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using OutWit.Common.Abstract;

namespace OutWit.Shared.Intelligence.Tools.Model
{
    /// <summary>
    /// How a call ended and what it answered: a status, the answer's parts in order, and for a call that did not
    /// succeed a safe code and words for the caller. Words of an exception reach a result only when the host chooses
    /// so (<see cref="IntelligenceToolDispatcher"/>).
    /// </summary>
    public sealed class IntelligenceToolResult : ModelBase
    {
        #region Functions

        /// <summary>
        /// A call that succeeded with a JSON answer.
        /// </summary>
        /// <param name="answer">The answer; copied.</param>
        /// <returns>The result.</returns>
        public static IntelligenceToolResult Succeeded(JsonElement answer)
        {
            return new IntelligenceToolResult { Status = IntelligenceToolStatus.Succeeded, Parts = [new IntelligenceToolJsonPart(answer)] };
        }

        /// <summary>
        /// A call that succeeded with a text answer.
        /// </summary>
        /// <param name="text">The answer.</param>
        /// <returns>The result.</returns>
        public static IntelligenceToolResult Succeeded(string text)
        {
            return new IntelligenceToolResult { Status = IntelligenceToolStatus.Succeeded, Parts = [new IntelligenceToolTextPart(text)] };
        }

        /// <summary>
        /// A call that succeeded with an answer of several parts: measurements, words, an image.
        /// </summary>
        /// <param name="parts">The parts, in the order they are to be read.</param>
        /// <returns>The result.</returns>
        public static IntelligenceToolResult Succeeded(IReadOnlyList<IntelligenceToolPart> parts)
        {
            ArgumentNullException.ThrowIfNull(parts);
            return new IntelligenceToolResult { Status = IntelligenceToolStatus.Succeeded, Parts = parts.ToList() };
        }

        /// <summary>
        /// A call that did not succeed.
        /// </summary>
        /// <param name="status">How it ended; not <see cref="IntelligenceToolStatus.Succeeded"/>.</param>
        /// <param name="message">Words for the caller.</param>
        /// <param name="code">A safe, stable code; null when the status says enough.</param>
        /// <returns>The result.</returns>
        /// <exception cref="ArgumentException">The status is <see cref="IntelligenceToolStatus.Succeeded"/>.</exception>
        public static IntelligenceToolResult Ended(IntelligenceToolStatus status, string message, string? code = null)
        {
            if (status == IntelligenceToolStatus.Succeeded)
                throw new ArgumentException("a call that succeeded has an answer, not words", nameof(status));

            return new IntelligenceToolResult { Status = status, Message = message ?? string.Empty, Code = code };
        }

        #endregion

        #region ModelBase

        /// <inheritdoc />
        public override bool Is(ModelBase modelBase, double tolerance = DEFAULT_TOLERANCE)
        {
            return modelBase is IntelligenceToolResult other &&
                   Status == other.Status &&
                   string.Equals(Tool, other.Tool, StringComparison.Ordinal) &&
                   InvocationId == other.InvocationId &&
                   string.Equals(Code, other.Code, StringComparison.Ordinal) &&
                   string.Equals(Message, other.Message, StringComparison.Ordinal) &&
                   Parts.Count == other.Parts.Count &&
                   Parts.Zip(other.Parts).All(pair => pair.First.Is(pair.Second, tolerance));
        }

        /// <inheritdoc />
        public override IntelligenceToolResult Clone()
        {
            return new IntelligenceToolResult
            {
                Status = Status, Tool = Tool, InvocationId = InvocationId, Code = Code, Message = Message,
                Parts = Parts.Select(part => (IntelligenceToolPart)part.Clone()).ToList()
            };
        }

        #endregion

        #region Properties

        /// <summary>
        /// How the call ended.
        /// </summary>
        public IntelligenceToolStatus Status { get; set; }

        /// <summary>
        /// The tool that was called.
        /// </summary>
        public string Tool { get; set; } = string.Empty;

        /// <summary>
        /// The call this result answers.
        /// </summary>
        public Guid InvocationId { get; set; }

        /// <summary>
        /// The answer's parts, in order; empty for a call that did not succeed.
        /// </summary>
        public IReadOnlyList<IntelligenceToolPart> Parts { get; set; } = [];

        /// <summary>
        /// A safe, stable code of why a call did not succeed; null when the status says enough.
        /// </summary>
        public string? Code { get; set; }

        /// <summary>
        /// Words for the caller of why a call did not succeed; empty for one that did.
        /// </summary>
        public string Message { get; set; } = string.Empty;

        /// <summary>
        /// Whether the call succeeded.
        /// </summary>
        public bool IsSucceeded => Status == IntelligenceToolStatus.Succeeded;

        /// <summary>
        /// The first JSON part of the answer, when there is one.
        /// </summary>
        public JsonElement? Json => Parts.OfType<IntelligenceToolJsonPart>().Select(part => (JsonElement?)part.Value).FirstOrDefault();

        #endregion
    }
}
