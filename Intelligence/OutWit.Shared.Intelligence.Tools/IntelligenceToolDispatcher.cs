using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace OutWit.Shared.Intelligence.Tools
{
    /// <summary>
    /// The dispatcher over a registry: resolve, validate, decide, run, check the answer, and say how the call ended.
    /// A fault of a tool is logged by the tool's name and the call's id and comes back as
    /// <see cref="IntelligenceToolStatus.Failed"/>, in the words the host chooses (by default, none of the exception's).
    /// </summary>
    public sealed class IntelligenceToolDispatcher : IIntelligenceToolDispatcher
    {
        #region Constants

        /// <summary>The code of a call to a tool that is not in the catalog.</summary>
        public const string UNKNOWN_TOOL = "unknown-tool";

        /// <summary>The code of a call whose arguments the tool does not take.</summary>
        public const string INVALID_ARGUMENTS = "invalid-arguments";

        /// <summary>The code of a call the host's policy denied.</summary>
        public const string DENIED = "denied";

        /// <summary>The code of a call that needs a person's approval.</summary>
        public const string APPROVAL_REQUIRED = "approval-required";

        /// <summary>The code of a call whose answer is not what the tool declares.</summary>
        public const string INVALID_ANSWER = "invalid-answer";

        /// <summary>The code of a tool's fault.</summary>
        public const string FAULT = "fault";

        #endregion

        #region Fields

        private readonly IIntelligenceToolRegistry m_registry;

        private readonly IIntelligenceToolPolicy m_policy;

        private readonly Func<string, Exception, string> m_describeFault;

        private readonly ILogger? m_logger;

        #endregion

        #region Constructors

        /// <summary>
        /// Creates the dispatcher.
        /// </summary>
        /// <param name="registry">The tools.</param>
        /// <param name="policy">The host's policy; null allows every call.</param>
        /// <param name="describeFault">The words of a tool's fault, from the tool's name and the exception; null says only that the tool failed.</param>
        /// <param name="logger">Where a fault is logged; null for nowhere.</param>
        public IntelligenceToolDispatcher(IIntelligenceToolRegistry registry, IIntelligenceToolPolicy? policy = null,
            Func<string, Exception, string>? describeFault = null, ILogger? logger = null)
        {
            m_registry = registry ?? throw new ArgumentNullException(nameof(registry));
            m_policy = policy ?? IntelligenceToolPolicyAllowAll.INSTANCE;
            m_describeFault = describeFault ?? ((tool, _) => $"the tool '{tool}' failed");
            m_logger = logger;
        }

        #endregion

        #region IIntelligenceToolDispatcher

        /// <inheritdoc />
        public async ValueTask<IntelligenceToolResult> InvokeAsync(IntelligenceToolInvocation invocation, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(invocation);
            cancellationToken.ThrowIfCancellationRequested();

            var tool = m_registry.Snapshot().Find(invocation.Name);
            if (tool == null)
                return Stamped(IntelligenceToolResult.Ended(IntelligenceToolStatus.NotAvailable, $"there is no tool '{invocation.Name}' here", UNKNOWN_TOOL), invocation);

            if (tool.Input.WhyNot(invocation.Arguments) is { } why)
                return Stamped(IntelligenceToolResult.Ended(IntelligenceToolStatus.InvalidArguments, why, INVALID_ARGUMENTS), invocation);

            var decision = await m_policy.DecideAsync(tool, invocation, cancellationToken).ConfigureAwait(false);
            switch (decision.Kind)
            {
                case IntelligenceToolDecisionKind.Deny:
                    return Stamped(IntelligenceToolResult.Ended(IntelligenceToolStatus.Refused, decision.Reason, DENIED), invocation);

                case IntelligenceToolDecisionKind.RequireApproval:
                    return Stamped(IntelligenceToolResult.Ended(IntelligenceToolStatus.ApprovalRequired, decision.Reason, APPROVAL_REQUIRED), invocation);
            }

            return Stamped(await RunAsync(tool, invocation, cancellationToken).ConfigureAwait(false), invocation);
        }

        #endregion

        #region Tools

        private async Task<IntelligenceToolResult> RunAsync(IntelligenceToolCatalogEntry tool, IntelligenceToolInvocation invocation, CancellationToken cancellationToken)
        {
            var name = tool.Definition.Name;
            IntelligenceToolResult result;
            try
            {
                result = await tool.Handler.InvokeAsync(invocation, cancellationToken).ConfigureAwait(false)
                         ?? throw new InvalidOperationException($"the handler of '{name}' gave no result");
            }
            catch (IntelligenceToolRefusedException refusal)
            {
                return IntelligenceToolResult.Ended(IntelligenceToolStatus.Refused, refusal.Message, refusal.Code);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                m_logger?.LogWarning(exception, "the tool {Tool} failed (call {InvocationId})", name, invocation.InvocationId);
                return IntelligenceToolResult.Ended(IntelligenceToolStatus.Failed, m_describeFault(name, exception), FAULT);
            }

            if (result.IsSucceeded && tool.Output != null && result.Json is { } answer && tool.Output.WhyNotAnswer(answer) is { } wrong)
            {
                m_logger?.LogWarning("the tool {Tool} answered otherwise than it declares (call {InvocationId}): {Why}", name, invocation.InvocationId, wrong);
                return IntelligenceToolResult.Ended(IntelligenceToolStatus.Failed, $"the answer of '{name}' is not what the tool declares: {wrong}", INVALID_ANSWER);
            }

            return result;
        }

        private static IntelligenceToolResult Stamped(IntelligenceToolResult result, IntelligenceToolInvocation invocation)
        {
            result.Tool = invocation.Name;
            result.InvocationId = invocation.InvocationId;
            return result;
        }

        #endregion
    }
}
