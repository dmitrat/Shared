using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using OutWit.Shared.Intelligence.Tools.Exceptions;
using OutWit.Shared.Intelligence.Tools.Interfaces;
using OutWit.Shared.Intelligence.Tools.Model;

namespace OutWit.Shared.Intelligence.Tools
{
    /// <summary>
    /// The dispatcher over a registry: resolve, validate, decide, run, check the answer, and say how the call ended.
    /// A fault of a tool is logged by the tool's name and the call's id and comes back as
    /// <see cref="IntelligenceToolStatus.Failed"/>, in the words the host chooses (by default, none of the exception's);
    /// so does a fault of the host's registry or policy. Only a decision that allows the call runs it: a decision the
    /// dispatcher does not know, or none, refuses it. A tool's steps reach the caller while the call runs and never after
    /// its result.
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

        /// <summary>The code of a fault of the host's registry or policy, before the tool ran.</summary>
        public const string DISPATCH_FAULT = "dispatch-fault";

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

            IntelligenceToolCatalogEntry? tool;
            IntelligenceToolDecision? decision;
            try
            {
                tool = m_registry.Snapshot().Find(invocation.Name);
                if (tool == null)
                    return Stamped(IntelligenceToolResult.Ended(IntelligenceToolStatus.NotAvailable, $"there is no tool '{invocation.Name}' here", UNKNOWN_TOOL), invocation);

                if (tool.Input.WhyNot(invocation.Arguments) is { } why)
                    return Stamped(IntelligenceToolResult.Ended(IntelligenceToolStatus.InvalidArguments, why, INVALID_ARGUMENTS), invocation);

                decision = await m_policy.DecideAsync(tool, invocation, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                m_logger?.LogWarning(exception, "the call of {Tool} could not be dispatched (call {InvocationId})", invocation.Name, invocation.InvocationId);
                return Stamped(IntelligenceToolResult.Ended(IntelligenceToolStatus.Failed, "the host could not decide on the call", DISPATCH_FAULT), invocation);
            }

            switch (decision?.Kind)
            {
                case IntelligenceToolDecisionKind.Allow:
                    return Stamped(await RunAsync(tool, invocation, cancellationToken).ConfigureAwait(false), invocation);

                case IntelligenceToolDecisionKind.RequireApproval:
                    return Stamped(IntelligenceToolResult.Ended(IntelligenceToolStatus.ApprovalRequired, decision.Reason, APPROVAL_REQUIRED), invocation);

                case IntelligenceToolDecisionKind.Deny:
                    return Stamped(IntelligenceToolResult.Ended(IntelligenceToolStatus.Refused, decision.Reason, DENIED), invocation);

                default:
                    // Fail closed: what the dispatcher does not know is no permission.
                    return Stamped(IntelligenceToolResult.Ended(IntelligenceToolStatus.Refused, "the host's policy did not allow the call", DENIED), invocation);
            }
        }

        #endregion

        #region Tools

        private async Task<IntelligenceToolResult> RunAsync(IntelligenceToolCatalogEntry tool, IntelligenceToolInvocation invocation, CancellationToken cancellationToken)
        {
            var name = tool.Name;
            IntelligenceToolResult result;
            var gate = invocation.Progress is { } progress ? new ProgressGate(progress) : null;
            try
            {
                var gated = gate is null ? invocation : invocation.Reporting(gate);
                result = await tool.Handler.InvokeAsync(gated, cancellationToken).ConfigureAwait(false)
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
            finally
            {
                gate?.Close();
            }

            // A tool that declares its answer answers in JSON, and as declared.
            if (result.IsSucceeded && tool.Output != null)
            {
                var wrong = result.Json is { } answer ? tool.Output.WhyNotAnswer(answer) : "the answer is not JSON";
                if (wrong != null)
                {
                    m_logger?.LogWarning("the tool {Tool} answered otherwise than it declares (call {InvocationId}): {Why}", name, invocation.InvocationId, wrong);
                    return IntelligenceToolResult.Ended(IntelligenceToolStatus.Failed, $"the answer of '{name}' is not what the tool declares: {wrong}", INVALID_ANSWER);
                }
            }

            return result;
        }

        // The result named for its call: a copy, so a result the handler keeps and gives again is never changed.
        private static IntelligenceToolResult Stamped(IntelligenceToolResult result, IntelligenceToolInvocation invocation)
        {
            var stamped = result.Clone();
            stamped.Tool = invocation.Name;
            stamped.InvocationId = invocation.InvocationId;
            return stamped;
        }

        #endregion

        #region Nested

        // Passes a tool's steps on while the call runs; a step said after the call ended is dropped.
        private sealed class ProgressGate(IProgress<IntelligenceToolStep> inner) : IProgress<IntelligenceToolStep>
        {
            private volatile bool m_isClosed;

            public void Report(IntelligenceToolStep value)
            {
                if (!m_isClosed)
                    inner.Report(value);
            }

            public void Close()
            {
                m_isClosed = true;
            }
        }

        #endregion
    }
}
