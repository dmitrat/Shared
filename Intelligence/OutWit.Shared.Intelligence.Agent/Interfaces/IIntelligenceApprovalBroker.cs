using System.Threading;
using System.Threading.Tasks;
using OutWit.Shared.Intelligence.Agent.Model;
using OutWit.Shared.Intelligence.Tools.Model;

namespace OutWit.Shared.Intelligence.Agent.Interfaces
{
    /// <summary>
    /// The host's way to ask a person to approve a call: a trusted user interface or an authenticated workflow, never the
    /// conversation. Without a broker, a call that needs approval is not run.
    /// </summary>
    public interface IIntelligenceApprovalBroker
    {
        /// <summary>
        /// Asks a person.
        /// </summary>
        /// <param name="request">The exact call.</param>
        /// <param name="cancellationToken">Cancels the asking: a cancelled request is not approved.</param>
        /// <returns>The approval the person gave; null when they declined.</returns>
        ValueTask<IntelligenceToolApproval?> AskAsync(IntelligenceApprovalRequest request, CancellationToken cancellationToken);
    }
}
