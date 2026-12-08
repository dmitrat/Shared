using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using OutWit.Shared.Intelligence.Providers;
using OutWit.Shared.Intelligence.Tools;

namespace OutWit.Shared.Intelligence.Agent
{
    /// <summary>
    /// The tool calls of a turn, run one after another through the host's dispatcher: each within the turn's budget of
    /// calls, none run again past the budget of repeats, a call that needs approval run only once the host's broker
    /// brings a person's approval, and every call answered, run or not, so the model and the history know what happened.
    /// </summary>
    internal sealed class IntelligenceAgentCalls
    {
        #region Fields

        private readonly IntelligenceAgentSessionOptions m_options;
        private readonly IIntelligenceToolDispatcher m_dispatcher;
        private readonly string m_sessionId;
        private readonly Action<IntelligenceAgentEventKind, string?, string?, string?, IntelligenceToolResult?, IntelligenceUsage?, double?, bool?> m_emit;
        private readonly Dictionary<string, int> m_seen = new(StringComparer.Ordinal);
        private int m_run;

        #endregion

        #region Constructors

        public IntelligenceAgentCalls(IntelligenceAgentSessionOptions options, IIntelligenceToolDispatcher dispatcher, string sessionId,
            Action<IntelligenceAgentEventKind, string?, string?, string?, IntelligenceToolResult?, IntelligenceUsage?, double?, bool?> emit)
        {
            m_options = options;
            m_dispatcher = dispatcher;
            m_sessionId = sessionId;
            m_emit = emit;
        }

        #endregion

        #region Functions

        /// <summary>
        /// Runs the calls of one of the model's messages.
        /// </summary>
        /// <returns>The tools' message, and why the turn must end, when it must.</returns>
        public async Task<(IntelligenceMessage Message, string? Ending)> RunAsync(IReadOnlyList<IntelligenceToolCallPart> calls, CancellationToken token)
        {
            var answers = new List<IntelligenceToolResultPart>();
            var repeats = 0;
            string? ending = null;
            foreach (var call in calls)
            {
                m_emit(IntelligenceAgentEventKind.ToolProposed, null, call.Name, call.CallId, null, null, null, null);
                if (m_run >= m_options.Budget.MaximumToolCalls)
                {
                    ending = $"the turn reached its limit of {m_options.Budget.MaximumToolCalls} tool calls";
                    answers.Add(NotRun(call, $"not run: {ending}"));
                    continue;
                }

                var key = call.Name + "\n" + Canonical(call.Arguments);
                m_seen[key] = m_seen.TryGetValue(key, out var times) ? times + 1 : 1;
                if (m_seen[key] > m_options.Budget.MaximumIdenticalCalls)
                {
                    repeats++;
                    answers.Add(NotRun(call, $"not run: this call, with these arguments, already ran {m_options.Budget.MaximumIdenticalCalls} time(s) in this turn"));
                    continue;
                }

                m_run++;
                var result = await RunAsync(call, token).ConfigureAwait(false);
                m_emit(IntelligenceAgentEventKind.ToolCompleted, result.Message, call.Name, call.CallId, result, null, null, null);
                answers.Add(Answer(call, result));
            }

            // A round of nothing but repeats makes no progress: the turn stops and says so.
            if (ending is null && repeats == calls.Count)
                ending = "the model repeated its calls without progress";

            return (IntelligenceMessage.Tools(answers.ToArray()), ending);
        }

        private async Task<IntelligenceToolResult> RunAsync(IntelligenceToolCallPart call, CancellationToken token)
        {
            using var arguments = JsonDocument.Parse(call.Arguments);
            var progress = new Progress(step => m_emit(IntelligenceAgentEventKind.ToolProgress, step.Words, call.Name, call.CallId, null, null, step.Share, null));
            m_emit(IntelligenceAgentEventKind.ToolStarted, null, call.Name, call.CallId, null, null, null, null);
            var result = await m_dispatcher.InvokeAsync(Invocation(call, arguments.RootElement, progress, null), token).ConfigureAwait(false);
            if (result.Status != IntelligenceToolStatus.ApprovalRequired || m_options.Approvals is null)
                return result;

            var proposal = new IntelligenceApprovalRequest { SessionId = m_sessionId, CallId = call.CallId, ToolName = call.Name, Arguments = call.Arguments, Reason = result.Message };
            m_emit(IntelligenceAgentEventKind.ApprovalRequested, proposal.Reason, call.Name, call.CallId, null, null, null, null);
            var approval = await m_options.Approvals.AskAsync(proposal, token).ConfigureAwait(false);

            // An approval answers this proposal alone.
            var isApproved = approval is not null && string.Equals(approval.ProposalId, proposal.ProposalId, StringComparison.Ordinal);
            m_emit(IntelligenceAgentEventKind.ApprovalResolved, null, call.Name, call.CallId, null, null, null, isApproved);
            if (!isApproved)
                return IntelligenceToolResult.Ended(IntelligenceToolStatus.Refused, "the person did not approve the call");

            // The policy decides again, now with the approval: it may still refuse.
            return await m_dispatcher.InvokeAsync(Invocation(call, arguments.RootElement, progress, approval), token).ConfigureAwait(false);
        }

        private IntelligenceToolInvocation Invocation(IntelligenceToolCallPart call, JsonElement arguments, IProgress<IntelligenceToolStep> progress, IntelligenceToolApproval? approval)
        {
            return new IntelligenceToolInvocation(call.Name, arguments)
            {
                CallId = call.CallId, Origin = m_options.Origin, SessionId = m_sessionId, Principal = m_options.Principal, Progress = progress, Approval = approval
            };
        }

        // What the model is told of a call's end: the answer, or how it ended and why, cut to the budget.
        private IntelligenceToolResultPart Answer(IntelligenceToolCallPart call, IntelligenceToolResult result)
        {
            var text = result.IsSucceeded
                ? string.Concat(result.Parts.Select(part => part switch
                {
                    IntelligenceToolJsonPart json => json.Value.GetRawText(),
                    IntelligenceToolTextPart words => words.Text,
                    _ => string.Empty
                }))
                : $"{result.Status}: {result.Message}";
            return new IntelligenceToolResultPart(call.CallId, IntelligenceAgentTurn.Cut(text, m_options.Budget.MaximumToolResultCharacters), !result.IsSucceeded);
        }

        private static IntelligenceToolResultPart NotRun(IntelligenceToolCallPart call, string why)
        {
            return new IntelligenceToolResultPart(call.CallId, why, isError: true);
        }

        // The same arguments written otherwise are the same call.
        private static string Canonical(string arguments)
        {
            try
            {
                using var document = JsonDocument.Parse(arguments);
                return JsonSerializer.Serialize(document.RootElement);
            }
            catch (JsonException)
            {
                return arguments;
            }
        }

        #endregion

        #region Nested

        private sealed class Progress(Action<IntelligenceToolStep> report) : IProgress<IntelligenceToolStep>
        {
            public void Report(IntelligenceToolStep value)
            {
                report(value);
            }
        }

        #endregion
    }
}
