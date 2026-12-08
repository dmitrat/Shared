using System.Threading;
using System.Threading.Tasks;
using OutWit.Shared.Intelligence.Tools.Model;

namespace OutWit.Shared.Intelligence.Tools.Interfaces
{
    /// <summary>
    /// The one way a call reaches a tool, whoever makes it: an embedded agent, an MCP server, a test. The tool is
    /// resolved in the registry's catalog, the arguments are held to its schema, the host's policy decides, the handler
    /// runs, a declared answer is held to its schema, and every ending is a typed result.
    /// </summary>
    public interface IIntelligenceToolDispatcher
    {
        /// <summary>
        /// Makes a call.
        /// </summary>
        /// <param name="invocation">The call.</param>
        /// <param name="cancellationToken">Cancels the call; a cancelled call throws <see cref="System.OperationCanceledException"/>.</param>
        /// <returns>How the call ended.</returns>
        ValueTask<IntelligenceToolResult> InvokeAsync(IntelligenceToolInvocation invocation, CancellationToken cancellationToken);
    }
}
