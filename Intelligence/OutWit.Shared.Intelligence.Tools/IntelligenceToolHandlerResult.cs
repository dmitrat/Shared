using System;
using System.Threading;
using System.Threading.Tasks;
using OutWit.Shared.Intelligence.Tools.Exceptions;
using OutWit.Shared.Intelligence.Tools.Interfaces;
using OutWit.Shared.Intelligence.Tools.Model;

namespace OutWit.Shared.Intelligence.Tools
{
    /// <summary>
    /// A handler written as a function from the call to its whole result, for a tool whose answer is more than one JSON
    /// value: measurements, words and an image. A refusal may be thrown as <see cref="IntelligenceToolRefusedException"/>;
    /// anything else thrown is the dispatcher's to make a failure of.
    /// </summary>
    public sealed class IntelligenceToolHandlerResult : IIntelligenceToolHandler
    {
        #region Fields

        private readonly Func<IntelligenceToolInvocation, CancellationToken, Task<IntelligenceToolResult>> m_function;

        #endregion

        #region Constructors

        /// <summary>
        /// Creates the handler.
        /// </summary>
        /// <param name="function">Takes the call, returns its result.</param>
        public IntelligenceToolHandlerResult(Func<IntelligenceToolInvocation, CancellationToken, Task<IntelligenceToolResult>> function)
        {
            m_function = function ?? throw new ArgumentNullException(nameof(function));
        }

        #endregion

        #region IIntelligenceToolHandler

        /// <inheritdoc />
        public async ValueTask<IntelligenceToolResult> InvokeAsync(IntelligenceToolInvocation invocation, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(invocation);
            return await m_function(invocation, cancellationToken).ConfigureAwait(false);
        }

        #endregion
    }
}
