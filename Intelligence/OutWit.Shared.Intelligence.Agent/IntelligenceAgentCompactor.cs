using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using OutWit.Shared.Intelligence.Agent.Model;
using OutWit.Shared.Intelligence.Clock;
using OutWit.Shared.Intelligence.Providers.Exceptions;
using OutWit.Shared.Intelligence.Providers.Model;

namespace OutWit.Shared.Intelligence.Agent
{
    /// <summary>
    /// Sums up the older turns of a conversation when its next request would not leave room for an answer: by the service,
    /// where it does that itself, or by the model, asked in words. The turn's clock stands meanwhile. A summary that does not
    /// come changes nothing: the turn goes on with the conversation as it is, and does not try again.
    /// </summary>
    internal sealed class IntelligenceAgentCompactor
    {
        #region Constants

        // What the service needs for its summary, its thinking included.
        private const int SERVICE_OUTPUT_TOKENS = 16000;

        // The least part of the limit that is worth a summary: where the instructions and the tools take most of it, summing up
        // every short turn would give nothing back.
        private const int WORTH = 8;

        private const string SUMMARY = "What was said in this conversation before this point, summed up:\n";

        private const string ASKED =
            """
            The application says this, not the person: the conversation so far no longer fits, and what you write now will stand in its place, with only the last messages after it. Do not answer the person and call no tool; write what you will need to go on:
            - what the person wants, has decided and asked you to remember, and in what language you speak;
            - the facts and numbers you go by, each with the name or id of what it came from;
            - what the tools have changed, and what they were refused;
            - word for word: what the person asked and was not yet answered, and any plan not yet carried out;
            - what is still open or not known. Add nothing that was not said.
            """;

        #endregion

        #region Fields

        private readonly IntelligenceAgentSessionOptions m_options;
        private readonly IntelligenceAgentRoom m_room;
        private readonly IntelligenceAgentHistory m_conversation;
        private readonly IntelligenceAgentModel m_model;
        private readonly IntelligenceAgentTurnEvents m_events;
        private readonly PausableClock m_clock;
        private readonly Func<IReadOnlyList<IntelligenceMessage>, IntelligenceConversationRequest> m_request;
        private readonly ILogger? m_logger;
        private bool m_isGivenUp;

        #endregion

        #region Constructors

        public IntelligenceAgentCompactor(IntelligenceAgentSessionOptions options, IntelligenceAgentRoom room, IntelligenceAgentHistory conversation, IntelligenceAgentModel model,
            IntelligenceAgentTurnEvents events, PausableClock clock, Func<IReadOnlyList<IntelligenceMessage>, IntelligenceConversationRequest> request, ILogger? logger)
        {
            m_options = options;
            m_room = room;
            m_conversation = conversation;
            m_model = model;
            m_events = events;
            m_clock = clock;
            m_request = request;
            m_logger = logger;
        }

        #endregion

        #region Functions

        /// <summary>
        /// Sums up the older turns, when there is a need and something to sum up.
        /// </summary>
        /// <param name="turn">Where the turn that runs begins in the history; its end when the turn has said nothing yet.</param>
        /// <param name="coming">The tokens of what is about to be added.</param>
        /// <param name="isFull">Whether a request was refused as too long: the need is shown.</param>
        /// <param name="token">Ends the turn.</param>
        /// <returns>Whether the conversation goes on from a summary it did not have before.</returns>
        public async Task<bool> CompactAsync(int turn, int coming, bool isFull, CancellationToken token)
        {
            if (m_options.Compaction is not { } policy || m_isGivenUp || !m_conversation.HasCut(turn))
                return false;

            var limit = await m_room.LimitAsync(token).ConfigureAwait(false);
            if (!isFull && (limit is not { } most || m_conversation.TokensWith(IntelligenceAgentSize.Beside(m_request([]))) + coming <= most))
                return false;

            var worth = isFull ? 0 : (limit ?? 0) / WORTH;
            var cut = m_conversation.Cut(turn, isFull ? 0 : policy.KeepTurns, (limit ?? int.MaxValue) / 2, worth);
            if (m_conversation.Tokens(cut) < worth)
                return false;

            m_events.Tell(IntelligenceAgentEventKind.HistoryCompacting);
            var response = await SummaryAsync(cut, token).ConfigureAwait(false);

            // What is too long for an answer is often too long to be summed up at once: then its first half is, and the rest,
            // where it still does not fit, the next time.
            while (response?.Stop == IntelligenceConversationStopKind.ContextFull && m_conversation.Earlier(turn, cut) is { } earlier)
            {
                cut = earlier;
                response = await SummaryAsync(cut, token).ConfigureAwait(false);
            }

            var words = response?.Message.Text.Trim();
            if (response is not { Stop: IntelligenceConversationStopKind.Complete } || string.IsNullOrEmpty(words) || response.Message.ToolCalls.Count > 0)
            {
                m_isGivenUp = true;
                m_logger?.LogWarning("the older turns of a conversation could not be summed up ({Stop}); it goes on as it is (turn {TurnId})", response?.Stop, m_events.TurnId);
                return false;
            }

            m_conversation.SumUp(cut, new IntelligenceMessage
            {
                Role = IntelligenceRole.User, Parts = [new IntelligenceTextPart(SUMMARY + words) { IsContext = true }],
                Continuation = response.Message.Continuation, ContinuationProvider = response.Message.ContinuationProvider
            });
            m_events.Tell(IntelligenceAgentEventKind.HistoryCompacted, words);
            return true;
        }

        private async Task<IntelligenceConversationResponse?> SummaryAsync(int cut, CancellationToken token)
        {
            m_clock.Pause();
            try
            {
                if (m_options.Provider.Capabilities.StateOf(IntelligenceCapability.Compaction) == IntelligenceCapabilityState.Supported)
                    try
                    {
                        return await AskAsync(cut, isService: true, token).ConfigureAwait(false);
                    }
                    catch (Exception exception) when (exception is IntelligenceCapabilityException or IntelligenceTransportException { Code: IntelligenceTransportErrorCode.Rejected, IsContextFull: false })
                    {
                        m_logger?.LogInformation("the service did not sum up a conversation; its model is asked in words (turn {TurnId})", m_events.TurnId);
                    }

                return await AskAsync(cut, isService: false, token).ConfigureAwait(false);
            }
            catch (IntelligenceTransportException exception) when (exception.IsContextFull)
            {
                return new IntelligenceConversationResponse { Stop = IntelligenceConversationStopKind.ContextFull };
            }
            catch (Exception exception) when (exception is IntelligenceCapabilityException or IntelligenceTransportException or IntelligenceEnvelopeException)
            {
                return null;
            }
            finally
            {
                m_clock.Resume();
            }
        }

        private async Task<IntelligenceConversationResponse> AskAsync(int cut, bool isService, CancellationToken token)
        {
            var response = await m_model.AskAsync(m_conversation, capabilities =>
            {
                var messages = m_conversation.Told(capabilities, cut);
                var words = m_options.Compaction?.Instructions;
                if (!isService)
                    messages.Add(IntelligenceMessage.User(string.IsNullOrWhiteSpace(words) ? ASKED : words));

                var request = m_request(messages);
                request.IsCompaction = isService;
                request.CompactionInstructions = isService ? words : null;
                request.MaximumOutputTokens = isService ? SERVICE_OUTPUT_TOKENS : request.MaximumOutputTokens;
                request.ToolChoice = isService ? request.ToolChoice : IntelligenceToolChoice.NONE;
                return request;
            }, token, isQuiet: true).ConfigureAwait(false);
            m_events.Spent(response.Usage);
            return response;
        }

        #endregion
    }
}
