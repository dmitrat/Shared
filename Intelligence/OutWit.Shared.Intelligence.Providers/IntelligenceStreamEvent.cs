using System;
using System.Collections.Generic;
using System.Linq;
using OutWit.Common.Abstract;
using OutWit.Common.Values;

namespace OutWit.Shared.Intelligence.Providers
{
    /// <summary>
    /// One event of a streamed answer, in order: its request, its place in the stream and what it says. Exactly one
    /// <see cref="IntelligenceStreamEventKind.Completed"/> or <see cref="IntelligenceStreamEventKind.Failed"/> ends a
    /// stream; a tool call is whole only at <see cref="IntelligenceStreamEventKind.ToolCallCompleted"/>.
    /// </summary>
    public sealed class IntelligenceStreamEvent : ModelBase
    {
        #region ModelBase

        /// <inheritdoc />
        public override bool Is(ModelBase modelBase, double tolerance = DEFAULT_TOLERANCE)
        {
            return modelBase is IntelligenceStreamEvent other && string.Equals(RequestId, other.RequestId, StringComparison.Ordinal) &&
                   Sequence == other.Sequence && Kind == other.Kind && string.Equals(Text, other.Text, StringComparison.Ordinal) &&
                   string.Equals(CallId, other.CallId, StringComparison.Ordinal) && string.Equals(ToolName, other.ToolName, StringComparison.Ordinal) &&
                   (Usage?.Is(other.Usage!) ?? other.Usage is null) && (Response?.Is(other.Response!) ?? other.Response is null) && Error == other.Error;
        }

        /// <inheritdoc />
        public override IntelligenceStreamEvent Clone()
        {
            return new IntelligenceStreamEvent
            {
                RequestId = RequestId, Sequence = Sequence, Kind = Kind, Text = Text, CallId = CallId, ToolName = ToolName,
                Usage = Usage?.Clone(), Response = Response?.Clone(), Error = Error
            };
        }

        #endregion

        #region Properties

        /// <summary>The request's correlation id.</summary>
        public string RequestId { get; set; } = string.Empty;

        /// <summary>The event's place in its stream, from 0, one more each event.</summary>
        public long Sequence { get; set; }

        /// <summary>What the event says.</summary>
        public IntelligenceStreamEventKind Kind { get; set; }

        /// <summary>More text, or more of a tool call's arguments.</summary>
        public string? Text { get; set; }

        /// <summary>The tool call the event is of.</summary>
        public string? CallId { get; set; }

        /// <summary>The tool's name, when a call starts and completes.</summary>
        public string? ToolName { get; set; }

        /// <summary>The tokens counted so far.</summary>
        public IntelligenceUsage? Usage { get; set; }

        /// <summary>The whole response, at the end.</summary>
        public IntelligenceConversationResponse? Response { get; set; }

        /// <summary>Why the stream broke off, when it did; null on a Failed event when what came could not be read.</summary>
        public IntelligenceTransportErrorCode? Error { get; set; }

        #endregion
    }
}
