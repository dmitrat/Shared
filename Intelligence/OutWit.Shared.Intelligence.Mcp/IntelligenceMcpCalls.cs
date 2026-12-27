using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using OutWit.Shared.Intelligence.Agent.Model;
using OutWit.Shared.Intelligence.Mcp.Model;
using OutWit.Shared.Intelligence.Tools.Interfaces;
using OutWit.Shared.Intelligence.Tools.Model;

namespace OutWit.Shared.Intelligence.Mcp
{
    /// <summary>
    /// The calls of a client: each through the dispatcher, and one the policy wants approved a second time once a person in
    /// the application approved it.
    /// </summary>
    internal sealed class IntelligenceMcpCalls
    {
        #region Constants

        /// <summary>How often a client is told that a person still decides: many give up on a request that says nothing for a minute.</summary>
        public static readonly TimeSpan PULSE = TimeSpan.FromSeconds(15);

        #endregion

        #region Fields

        private readonly IIntelligenceToolDispatcher m_dispatcher;

        private readonly IntelligenceMcpServerOptions m_options;

        private readonly ILogger m_logger;

        #endregion

        #region Constructors

        public IntelligenceMcpCalls(IIntelligenceToolDispatcher dispatcher, IntelligenceMcpServerOptions options, ILogger logger)
        {
            m_dispatcher = dispatcher;
            m_options = options;
            m_logger = logger;
        }

        #endregion

        #region Functions

        /// <summary>
        /// Makes a call.
        /// </summary>
        /// <param name="call">The call.</param>
        /// <param name="progress">Tells the client the call's steps; null when it asked for none.</param>
        /// <param name="cancellationToken">Cancels the call, and the asking for its approval.</param>
        /// <returns>How it ended.</returns>
        public async Task<IntelligenceToolResult> RunAsync(IntelligenceToolInvocation call, IntelligenceMcpProgress? progress, CancellationToken cancellationToken)
        {
            var result = await m_dispatcher.InvokeAsync(Of(call, progress, null), cancellationToken).ConfigureAwait(false);
            if (result.Status != IntelligenceToolStatus.ApprovalRequired)
                return result;

            if (m_options.Approvals is null)
                return Refused($"not run: the call needs a person's approval, and nobody can be asked here ({result.Message})");

            var proposal = new IntelligenceApprovalRequest
            {
                SessionId = call.SessionId ?? string.Empty, CallId = call.CallId, ToolName = call.Name, Arguments = call.Arguments.GetRawText(), Reason = result.Message,
                Origin = call.Origin, Caller = call.Caller
            };

            IntelligenceToolApproval? approval;
            try
            {
                approval = await WaitAsync(m_options.Approvals.AskAsync(proposal, cancellationToken).AsTask(), progress, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                m_logger.LogWarning(exception, "the approval of {Tool} could not be asked for", call.Name);
                return Refused("not run: the call needs a person's approval, and it could not be asked for");
            }

            // An approval answers this proposal alone.
            if (approval is null || !string.Equals(approval.ProposalId, proposal.ProposalId, StringComparison.Ordinal))
                return Refused("not run: the person did not approve the call");

            // The policy decides again, now with the approval: it may still refuse.
            cancellationToken.ThrowIfCancellationRequested();
            return await m_dispatcher.InvokeAsync(Of(call, progress, approval), cancellationToken).ConfigureAwait(false);
        }

        #endregion

        #region Tools

        private async Task<IntelligenceToolApproval?> WaitAsync(Task<IntelligenceToolApproval?> asked, IntelligenceMcpProgress? progress, CancellationToken cancellationToken)
        {
            if (progress is not null)
            {
                progress.Report(new IntelligenceToolStep($"waiting for a person's approval in {(m_options.Title.Length > 0 ? m_options.Title : m_options.Name)}"));
                while (await Task.WhenAny(asked, Task.Delay(Pulse, cancellationToken)).ConfigureAwait(false) != asked)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    progress.Pulse();
                }
            }

            return await asked.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        private static IntelligenceToolInvocation Of(IntelligenceToolInvocation call, IntelligenceMcpProgress? progress, IntelligenceToolApproval? approval)
        {
            return new IntelligenceToolInvocation(call.Name, call.Arguments)
            {
                CallId = call.CallId, SessionId = call.SessionId, Origin = call.Origin, Principal = call.Principal, Caller = call.Caller,
                Progress = progress, Approval = approval
            };
        }

        private static IntelligenceToolResult Refused(string words)
        {
            return IntelligenceToolResult.Ended(IntelligenceToolStatus.Refused, words);
        }

        #endregion

        #region Properties

        /// <summary>How often a client is told that a person still decides.</summary>
        internal TimeSpan Pulse { get; set; } = PULSE;

        #endregion
    }
}
