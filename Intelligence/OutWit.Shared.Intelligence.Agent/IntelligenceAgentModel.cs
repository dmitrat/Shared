using System;
using System.Linq;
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
        #region Constants

        private static readonly IntelligenceCapabilities BLIND = IntelligenceCapabilities.Known((IntelligenceCapability.VisionInput, IntelligenceCapabilityState.Unsupported));

        #endregion

        #region Fields

        private readonly IntelligenceAgentSessionOptions m_options;

        private readonly PausableClock m_clock;

        private readonly IntelligenceAgentTurnEvents m_events;

        private bool m_isLoading;

        private bool m_hasSpoken;

        private bool m_isQuiet;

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
        /// <param name="conversation">The conversation the request is made of.</param>
        /// <param name="request">The request, for what the model can be given.</param>
        /// <param name="token">Ends the turn.</param>
        /// <param name="isQuiet">Whether the message is not for the person: it is not told as it comes.</param>
        /// <returns>The message and why it stopped.</returns>
        public async Task<IntelligenceConversationResponse> AskAsync(IntelligenceAgentHistory conversation, Func<IntelligenceCapabilities, IntelligenceConversationRequest> request, CancellationToken token,
            bool isQuiet = false)
        {
            m_isQuiet = isQuiet;
            var known = m_options.Provider.Capabilities;
            var asked = request(known);
            try
            {
                return await AskAsync(asked, token).ConfigureAwait(false);
            }
            catch (IntelligenceCapabilityException exception) when (IsNews(exception.Capability, known))
            {
                // The provider learned from this request that its model takes no images: it is asked with their descriptions.
                return await AskAsync(request(m_options.Provider.Capabilities), token).ConfigureAwait(false);
            }
            catch (IntelligenceTransportException refusal) when (refusal is { Code: IntelligenceTransportErrorCode.Rejected, IsContextFull: false, IsModelMissing: false } && !m_hasSpoken &&
                known.StateOf(IntelligenceCapability.VisionInput) == IntelligenceCapabilityState.Unknown && Images(request(BLIND)) < Images(asked))
            {
                // The image stays in the history: a server that refuses it, and never said its model does not see, would
                // refuse every later turn too. An answer without it shows what the refusal was about.
                if (await DescribedAsync(request(BLIND), token).ConfigureAwait(false) is not { } response)
                    throw;

                conversation.IsBlind = true;
                return response;
            }
        }

        private async Task<IntelligenceConversationResponse?> DescribedAsync(IntelligenceConversationRequest request, CancellationToken token)
        {
            try
            {
                return await AskAsync(request, token).ConfigureAwait(false);
            }
            catch (IntelligenceTransportException)
            {
                return null;
            }
        }

        private static int Images(IntelligenceConversationRequest request)
        {
            return request.Messages.SelectMany(message => message.Parts)
                .Sum(part => part is IntelligenceToolResultPart result ? result.Content.OfType<IntelligenceImagePart>().Count() : part is IntelligenceImagePart ? 1 : 0);
        }

        private bool IsNews(IntelligenceCapability capability, IntelligenceCapabilities known)
        {
            return capability is IntelligenceCapability.VisionInput or IntelligenceCapability.ImageToolResults &&
                   known.StateOf(capability) != IntelligenceCapabilityState.Unsupported &&
                   m_options.Provider.Capabilities.StateOf(capability) == IntelligenceCapabilityState.Unsupported;
        }

        private async Task<IntelligenceConversationResponse> AskAsync(IntelligenceConversationRequest request, CancellationToken token)
        {
            m_hasSpoken = false;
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

                    case IntelligenceStreamEventKind.TextDelta when m_isQuiet:
                        break;

                    case IntelligenceStreamEventKind.TextDelta:
                        m_hasSpoken = true;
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
