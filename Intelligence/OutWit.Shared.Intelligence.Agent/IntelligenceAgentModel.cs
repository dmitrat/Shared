using System.Threading;
using System.Threading.Tasks;
using OutWit.Shared.Intelligence.Agent.Model;
using OutWit.Shared.Intelligence.Clock;
using OutWit.Shared.Intelligence.Providers.Exceptions;
using OutWit.Shared.Intelligence.Providers.Interfaces;
using OutWit.Shared.Intelligence.Providers.Model;

namespace OutWit.Shared.Intelligence.Agent
{
    /// <summary>
    /// Asks a turn's model: its answer streamed where the provider can, told as it comes. While its server loads the model
    /// the turn's clock stands: the time is neither the model's nor the person's.
    /// </summary>
    internal sealed class IntelligenceAgentModel
    {
        #region Fields

        private readonly IntelligenceAgentSessionOptions m_options;

        private readonly PausableClock m_clock;

        private readonly IntelligenceAgentTurnEvents m_events;

        private bool m_isLoading;

        #endregion

        #region Constructors

        public IntelligenceAgentModel(IntelligenceAgentSessionOptions options, PausableClock clock, IntelligenceAgentTurnEvents events)
        {
            m_options = options;
            m_clock = clock;
            m_events = events;
        }

        #endregion

        #region Functions

        /// <summary>
        /// The model's next message.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <param name="token">Ends the turn.</param>
        /// <returns>The message and why it stopped.</returns>
        public async Task<IntelligenceConversationResponse> AskAsync(IntelligenceConversationRequest request, CancellationToken token)
        {
            if (!m_options.IsStreamed || m_options.Provider is not IIntelligenceStreamingProvider streaming)
                return await m_options.Provider.ConverseAsync(request, token).WaitAsync(token).ConfigureAwait(false);

            try
            {
                return await StreamAsync(streaming, request, token).ConfigureAwait(false);
            }
            finally
            {
                Loaded();
            }
        }

        private async Task<IntelligenceConversationResponse> StreamAsync(IIntelligenceStreamingProvider streaming, IntelligenceConversationRequest request, CancellationToken token)
        {
            await foreach (var item in streaming.StreamAsync(request, token).WithCancellation(token).ConfigureAwait(false))
            {
                switch (item.Kind)
                {
                    case IntelligenceStreamEventKind.ModelLoading:
                        Loading();
                        continue;

                    case IntelligenceStreamEventKind.TextDelta:
                        m_events.Tell(IntelligenceAgentEventKind.TextDelta, item.Text);
                        break;

                    case IntelligenceStreamEventKind.Completed when item.Response is { } response:
                        return response;

                    case IntelligenceStreamEventKind.Completed:
                        throw new IntelligenceEnvelopeException(request.Label);

                    case IntelligenceStreamEventKind.Failed:
                        if (item.Error is { } error)
                            throw new IntelligenceTransportException(request.Label, error);

                        throw new IntelligenceEnvelopeException(request.Label);
                }

                Loaded();
            }

            throw new IntelligenceTransportException(request.Label, IntelligenceTransportErrorCode.Network);
        }

        private void Loading()
        {
            if (m_isLoading)
                return;

            m_isLoading = true;
            m_clock.Pause();
            m_events.Tell(IntelligenceAgentEventKind.ModelLoading);
        }

        private void Loaded()
        {
            if (!m_isLoading)
                return;

            m_isLoading = false;
            m_clock.Resume();
        }

        #endregion
    }
}
