using System.Threading;
using System.Threading.Tasks;
using OutWit.Shared.Intelligence.Providers.Exceptions;
using OutWit.Shared.Intelligence.Providers.Model;
using OutWit.Shared.Intelligence.Providers.Utils;

namespace OutWit.Shared.Intelligence.Providers.Interfaces
{
    /// <summary>
    /// A provider that holds a conversation: messages in turn, tools a model may call, images where the endpoint takes
    /// them. Offered by the same provider object as <see cref="IIntelligenceProvider"/>, so a host tests for it; a
    /// provider without it still answers single requests and is not offered for tool use. A provider carries the
    /// conversation only: it runs no tool, decides nothing and keeps no history.
    /// </summary>
    public interface IIntelligenceConversationProvider : IIntelligenceProvider
    {
        /// <summary>
        /// Asks the model for its next message.
        /// </summary>
        /// <param name="request">The turn.</param>
        /// <param name="cancellationToken">Cancels the request.</param>
        /// <returns>The model's answer.</returns>
        /// <exception cref="IntelligenceTransportException">No answer was reached.</exception>
        /// <exception cref="IntelligenceEnvelopeException">The answer could not be read.</exception>
        /// <exception cref="IntelligenceCapabilityException">The request asks what the endpoint cannot do.</exception>
        /// <exception cref="System.ArgumentException">The conversation is not well formed (<see cref="IntelligenceConversationCheck"/>).</exception>
        Task<IntelligenceConversationResponse> ConverseAsync(IntelligenceConversationRequest request, CancellationToken cancellationToken = default);

        /// <summary>
        /// What the endpoint and the connection's model can do.
        /// </summary>
        IntelligenceCapabilities Capabilities { get; }
    }
}
