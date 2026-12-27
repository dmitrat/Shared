using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using OutWit.Shared.Intelligence.Tools.Exceptions;
using OutWit.Shared.Intelligence.Tools.Interfaces;
using OutWit.Shared.Intelligence.Tools.Model;

namespace OutWit.Shared.Intelligence.Tools
{
    /// <summary>
    /// A handler written as a function from the arguments to a JSON answer: the common shape of an application's tool.
    /// A refusal is thrown as <see cref="IntelligenceToolRefusedException"/>; anything else thrown is the dispatcher's
    /// to make a failure of.
    /// </summary>
    public sealed class IntelligenceToolHandlerJson : IIntelligenceToolHandler
    {
        #region Fields

        private readonly Func<IntelligenceToolInvocation, CancellationToken, Task<JsonElement>> m_function;

        #endregion

        #region Constructors

        /// <summary>
        /// Creates the handler of a tool that answers in a moment.
        /// </summary>
        /// <param name="function">Takes the arguments, returns the answer.</param>
        public IntelligenceToolHandlerJson(Func<JsonElement, CancellationToken, Task<JsonElement>> function)
        {
            ArgumentNullException.ThrowIfNull(function);
            m_function = (invocation, ct) => function(invocation.Arguments, ct);
        }

        /// <summary>
        /// Creates the handler of a tool that says its steps while it goes.
        /// </summary>
        /// <param name="function">Takes the arguments and the progress (null when no one listens), returns the answer.</param>
        public IntelligenceToolHandlerJson(Func<JsonElement, IProgress<IntelligenceToolStep>?, CancellationToken, Task<JsonElement>> function)
        {
            ArgumentNullException.ThrowIfNull(function);
            m_function = (invocation, ct) => function(invocation.Arguments, invocation.Progress, ct);
        }

        private IntelligenceToolHandlerJson(Func<IntelligenceToolInvocation, CancellationToken, Task<JsonElement>> function)
        {
            m_function = function;
        }

        #endregion

        #region Functions

        /// <summary>
        /// The handler of a tool that needs the whole call: one that asks a person
        /// (<see cref="IntelligenceToolInvocation.PersonIsAsked"/>), or acts for the call's session or principal.
        /// </summary>
        /// <param name="function">Takes the call, returns the answer.</param>
        /// <returns>The handler.</returns>
        public static IntelligenceToolHandlerJson OfCall(Func<IntelligenceToolInvocation, CancellationToken, Task<JsonElement>> function)
        {
            ArgumentNullException.ThrowIfNull(function);
            return new IntelligenceToolHandlerJson(function);
        }

        #endregion

        #region IIntelligenceToolHandler

        /// <inheritdoc />
        public async ValueTask<IntelligenceToolResult> InvokeAsync(IntelligenceToolInvocation invocation, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(invocation);

            try
            {
                return IntelligenceToolResult.Succeeded(await m_function(invocation, cancellationToken).ConfigureAwait(false));
            }
            catch (IntelligenceToolRefusedException refusal)
            {
                return IntelligenceToolResult.Ended(IntelligenceToolStatus.Refused, refusal.Message, refusal.Code);
            }
        }

        #endregion
    }
}
