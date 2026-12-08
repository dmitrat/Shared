using System.Threading;
using System.Threading.Tasks;

namespace OutWit.Shared.Intelligence.Providers.Interfaces
{
    /// <summary>
    /// Where a provider reads its key, once a request. A desktop host reads it from the operating system's credential
    /// store each time; a server holds the one key a job brought; a key-less local server has none.
    /// </summary>
    public interface IIntelligenceKeySource
    {
        /// <summary>
        /// The key for one request.
        /// </summary>
        /// <param name="cancellationToken">Cancellation of the read.</param>
        /// <returns>The key, or null when none is available.</returns>
        Task<string?> GetKeyAsync(CancellationToken cancellationToken = default);
    }
}
