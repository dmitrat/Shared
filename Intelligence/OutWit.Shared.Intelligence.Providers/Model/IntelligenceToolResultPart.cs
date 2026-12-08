using System;
using System.Collections.Generic;
using System.Linq;
using OutWit.Common.Abstract;
using OutWit.Common.Values;

namespace OutWit.Shared.Intelligence.Providers.Model
{
    /// <summary>
    /// A tool's answer to one call, as the model is told it: the call it answers, its content (text, and images where
    /// the endpoint takes them), and whether the call failed.
    /// </summary>
    public sealed class IntelligenceToolResultPart : IntelligencePart
    {
        #region Constructors

        /// <summary>
        /// Creates the part.
        /// </summary>
        /// <param name="callId">The id of the call it answers.</param>
        /// <param name="content">The answer: text and image parts; copied.</param>
        /// <param name="isError">Whether the call failed or was refused.</param>
        public IntelligenceToolResultPart(string callId, IReadOnlyList<IntelligencePart> content, bool isError = false)
        {
            CallId = callId ?? string.Empty;
            Content = (content ?? throw new ArgumentNullException(nameof(content))).Select(part => (IntelligencePart)part.Clone()).ToList();
            IsError = isError;
        }

        /// <summary>
        /// Creates the part of an answer that is text.
        /// </summary>
        /// <param name="callId">The id of the call it answers.</param>
        /// <param name="text">The answer.</param>
        /// <param name="isError">Whether the call failed or was refused.</param>
        public IntelligenceToolResultPart(string callId, string text, bool isError = false)
            : this(callId, [new IntelligenceTextPart(text)], isError)
        {
        }

        #endregion

        #region ModelBase

        /// <inheritdoc />
        public override bool Is(ModelBase modelBase, double tolerance = DEFAULT_TOLERANCE)
        {
            return modelBase is IntelligenceToolResultPart other && string.Equals(CallId, other.CallId, StringComparison.Ordinal) &&
                   IsError == other.IsError && Content.Count == other.Content.Count && Content.Zip(other.Content).All(pair => pair.First.Is(pair.Second, tolerance));
        }

        /// <inheritdoc />
        public override IntelligenceToolResultPart Clone()
        {
            return new IntelligenceToolResultPart(CallId, Content, IsError);
        }

        #endregion

        #region Properties

        /// <summary>
        /// The id of the call it answers.
        /// </summary>
        public string CallId { get; }

        /// <summary>
        /// The answer: text and image parts.
        /// </summary>
        public IReadOnlyList<IntelligencePart> Content { get; }

        /// <summary>
        /// Whether the call failed or was refused.
        /// </summary>
        public bool IsError { get; }

        #endregion
    }
}
