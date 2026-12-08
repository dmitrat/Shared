using System.Collections.Generic;
using System.Threading;
using OutWit.Shared.Intelligence.Providers.Model;

namespace OutWit.Shared.Intelligence.Providers.Interfaces
{
    /// <summary>
    /// A conversation provider that tells its answer as it comes. The events end with exactly one Completed, whose
    /// response is what <see cref="IIntelligenceConversationProvider.ConverseAsync"/> would have answered, or one Failed;
    /// a stream cut off is Failed, never a completion. A tool call is whole only at ToolCallCompleted. A request that
    /// reaches no answer at all throws as ConverseAsync does; a cancelled stream throws <see cref="System.OperationCanceledException"/>.
    /// </summary>
    public interface IIntelligenceStreamingProvider : IIntelligenceConversationProvider
    {
        /// <summary>
        /// Asks the model for its next message, told as it comes.
        /// </summary>
        /// <param name="request">The turn.</param>
        /// <param name="cancellationToken">Cancels the request and the stream.</param>
        /// <returns>The events, in order.</returns>
        IAsyncEnumerable<IntelligenceStreamEvent> StreamAsync(IntelligenceConversationRequest request, CancellationToken cancellationToken = default);
    }
}
