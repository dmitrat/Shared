using System.Threading;
using System.Threading.Tasks;
using OutWit.Shared.Intelligence.Tools.Exceptions;
using OutWit.Shared.Intelligence.Tools.Model;

namespace OutWit.Shared.Intelligence.Tools.Interfaces
{
    /// <summary>
    /// Runs a tool. Called by the dispatcher only, after the arguments were held to the schema and the host's policy
    /// allowed the call; a handler checks what only the application knows (the data, the state, the entities named).
    /// </summary>
    public interface IIntelligenceToolHandler
    {
        /// <summary>
        /// Runs the call.
        /// </summary>
        /// <param name="invocation">The call: its arguments, held to the schema, and the host's facts.</param>
        /// <param name="cancellationToken">Cancels the call.</param>
        /// <returns>The result; a refusal may also be thrown as <see cref="IntelligenceToolRefusedException"/>.</returns>
        ValueTask<IntelligenceToolResult> InvokeAsync(IntelligenceToolInvocation invocation, CancellationToken cancellationToken);
    }
}
