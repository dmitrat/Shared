using System.Threading;
using System.Threading.Tasks;
using OutWit.Shared.Intelligence.Providers.Model;

namespace OutWit.Shared.Intelligence.Providers.Interfaces
{
    /// <summary>
    /// The models of a provider's service: a provider that can list them implements this on the same object. Asking costs
    /// no tokens, so it is also how a connection is checked.
    /// </summary>
    public interface IIntelligenceModelCatalog
    {
        /// <summary>
        /// The models the service offers with the connection's key.
        /// </summary>
        /// <param name="cancellationToken">Cancels the request.</param>
        /// <returns>The models, or why there are none; only a cancellation is thrown.</returns>
        Task<IntelligenceModelList> ListAsync(CancellationToken cancellationToken = default);

        /// <summary>
        /// One model.
        /// </summary>
        /// <param name="modelId">The model's id; null or empty for the connection's.</param>
        /// <param name="cancellationToken">Cancels the request.</param>
        /// <returns>The model; null when the service does not know it, or could not be asked.</returns>
        Task<IntelligenceModelInfo?> FindAsync(string? modelId, CancellationToken cancellationToken = default);
    }
}
