using System.Threading;
using System.Threading.Tasks;
using OutWit.Shared.Intelligence.Tools.Interfaces;
using OutWit.Shared.Intelligence.Tools.Model;

namespace OutWit.Shared.Intelligence.Tools
{
    /// <summary>
    /// The policy that allows every call: for a host whose tools are all a user's own acts, as an application's command
    /// line is. A host that needs more says so with a policy of its own.
    /// </summary>
    public sealed class IntelligenceToolPolicyAllowAll : IIntelligenceToolPolicy
    {
        #region Constants

        /// <summary>
        /// The one instance.
        /// </summary>
        public static readonly IntelligenceToolPolicyAllowAll INSTANCE = new();

        #endregion

        #region IIntelligenceToolPolicy

        /// <inheritdoc />
        public ValueTask<IntelligenceToolDecision> DecideAsync(IntelligenceToolCatalogEntry tool, IntelligenceToolInvocation invocation, CancellationToken cancellationToken)
        {
            return new ValueTask<IntelligenceToolDecision>(IntelligenceToolDecision.ALLOW);
        }

        #endregion
    }
}
