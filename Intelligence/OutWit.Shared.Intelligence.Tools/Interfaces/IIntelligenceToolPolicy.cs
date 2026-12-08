using System.Threading;
using System.Threading.Tasks;
using OutWit.Shared.Intelligence.Tools.Model;

namespace OutWit.Shared.Intelligence.Tools.Interfaces
{
    /// <summary>
    /// The host's decision about each call: whether it may run, must not, or needs a person's approval first. Asked by
    /// the dispatcher after the arguments were held to the schema and before the handler runs; the decision is the
    /// host's, never the model's or the caller's.
    /// </summary>
    public interface IIntelligenceToolPolicy
    {
        /// <summary>
        /// Decides about a call.
        /// </summary>
        /// <param name="tool">The tool called, as the catalog has it.</param>
        /// <param name="invocation">The call, with the host's facts.</param>
        /// <param name="cancellationToken">Cancels the decision.</param>
        /// <returns>The decision.</returns>
        ValueTask<IntelligenceToolDecision> DecideAsync(IntelligenceToolCatalogEntry tool, IntelligenceToolInvocation invocation, CancellationToken cancellationToken);
    }
}
