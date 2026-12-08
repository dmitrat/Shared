using System.Threading;
using System.Threading.Tasks;
using OutWit.Shared.Intelligence.Providers.Exceptions;
using OutWit.Shared.Intelligence.Providers.Model;

namespace OutWit.Shared.Intelligence.Providers.Interfaces
{
    /// <summary>
    /// Sends structured requests to one vendor's model over one connection. The caller owns prompts, schemas and
    /// the validation of answers; a provider only transports a request and reports the answer or a categorized
    /// failure. Made by an <see cref="IIntelligenceProviderFactory"/>.
    /// </summary>
    public interface IIntelligenceProvider
    {
        /// <summary>
        /// Sends one request to the model.
        /// </summary>
        /// <param name="request">The instructions, content, answer schema and output limit.</param>
        /// <param name="cancellationToken">The caller's cancellation; the connection's own timeout is separate.</param>
        /// <returns>The model's answer with its stop category, model and token usage.</returns>
        /// <exception cref="IntelligenceTransportException">The service did not answer, or the connection is not usable.</exception>
        /// <exception cref="IntelligenceEnvelopeException">The service answered with an envelope that could not be read.</exception>
        /// <exception cref="System.OperationCanceledException">The caller cancelled.</exception>
        Task<IntelligenceResponse> SendAsync(IntelligenceRequest request, CancellationToken cancellationToken = default);

        /// <summary>
        /// The stable provider key, the same as its factory's.
        /// </summary>
        string ProviderKey { get; }

        /// <summary>
        /// The provider's name and the connection's default model.
        /// </summary>
        IntelligenceDescriptor Descriptor { get; }
    }
}
