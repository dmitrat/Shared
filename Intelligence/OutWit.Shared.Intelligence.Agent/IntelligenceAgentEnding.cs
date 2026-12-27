using System;
using OutWit.Shared.Intelligence.Agent.Model;
using OutWit.Shared.Intelligence.Providers.Exceptions;
using OutWit.Shared.Intelligence.Providers.Model;

namespace OutWit.Shared.Intelligence.Agent
{
    /// <summary>
    /// How a turn ended: the code and the words of its last event, and what a failure of the service left known.
    /// </summary>
    internal sealed class IntelligenceAgentEnding
    {
        #region Constants

        private const int PAYMENT_REQUIRED = 402;

        #endregion

        #region Constructors

        public IntelligenceAgentEnding(IntelligenceTurnEnding ending, string words)
        {
            Ending = ending;
            Words = words;
        }

        #endregion

        #region Functions

        /// <summary>
        /// The ending of a turn whose model gave its last message.
        /// </summary>
        public static IntelligenceAgentEnding Of(IntelligenceConversationResponse response)
        {
            return response.Stop switch
            {
                IntelligenceConversationStopKind.Complete when response.Message.Parts.Count == 0 => new(IntelligenceTurnEnding.EmptyAnswer, "the model gave an empty answer"),
                IntelligenceConversationStopKind.Complete => new(IntelligenceTurnEnding.Completed, response.Message.Text),
                IntelligenceConversationStopKind.OutputLimit => new(IntelligenceTurnEnding.OutputLimit, "the model's answer reached its output limit"),
                IntelligenceConversationStopKind.Refused => new(IntelligenceTurnEnding.Declined, "the model declined to answer"),
                IntelligenceConversationStopKind.ContextFull => new(IntelligenceTurnEnding.ContextFull, "the conversation no longer fits the model's context"),
                _ => new(IntelligenceTurnEnding.CutOff, "the model's answer was cut off")
            };
        }

        /// <summary>
        /// The ending of a turn whose request reached no answer.
        /// </summary>
        public static IntelligenceAgentEnding Of(IntelligenceTransportException exception)
        {
            var ending = exception switch
            {
                { IsContextFull: true } => IntelligenceTurnEnding.ContextFull,
                { IsModelMissing: true } => IntelligenceTurnEnding.ModelMissing,
                { Code: IntelligenceTransportErrorCode.Throttled } or { StatusCode: PAYMENT_REQUIRED } => IntelligenceTurnEnding.LimitReached,
                { Code: IntelligenceTransportErrorCode.AccessDenied or IntelligenceTransportErrorCode.NotConfigured } => IntelligenceTurnEnding.KeyRefused,
                { Code: IntelligenceTransportErrorCode.Unavailable or IntelligenceTransportErrorCode.Network or IntelligenceTransportErrorCode.Timeout } => IntelligenceTurnEnding.Unreachable,
                _ => IntelligenceTurnEnding.Failed
            };
            var words = ending switch
            {
                IntelligenceTurnEnding.ContextFull => "the conversation no longer fits the model's context",
                IntelligenceTurnEnding.ModelMissing => "the service does not have the model",
                _ => $"the model could not be reached ({exception.Code})"
            };
            return new IntelligenceAgentEnding(ending, words) { TransportError = exception.Code, RetryAfter = exception.RetryAfter };
        }

        /// <summary>
        /// The same ending with the host's words for its answer: the person has one, whatever the model did.
        /// </summary>
        public IntelligenceAgentEnding Answered(string words)
        {
            return new IntelligenceAgentEnding(Ending, words) { IsAnswered = true };
        }

        #endregion

        #region Properties

        public IntelligenceTurnEnding Ending { get; }

        public string Words { get; }

        public IntelligenceTransportErrorCode? TransportError { get; private init; }

        public TimeSpan? RetryAfter { get; private init; }

        public IntelligenceCapability? Capability { get; init; }

        public bool IsAnswered { get; private init; }

        /// <summary>
        /// The kind of the turn's last event.
        /// </summary>
        public IntelligenceAgentEventKind Kind => Ending switch
        {
            IntelligenceTurnEnding.Completed => IntelligenceAgentEventKind.TurnCompleted,
            _ when IsAnswered => IntelligenceAgentEventKind.TurnCompleted,
            IntelligenceTurnEnding.Cancelled => IntelligenceAgentEventKind.TurnCancelled,
            _ => IntelligenceAgentEventKind.TurnFailed
        };

        #endregion
    }
}
