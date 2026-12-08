using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using OutWit.Shared.Intelligence.Agent.Model;
using OutWit.Shared.Intelligence.Providers.Model;
using OutWit.Shared.Intelligence.Tools.Interfaces;
using OutWit.Shared.Intelligence.Tools.Model;

namespace OutWit.Shared.Intelligence.Agent
{
    /// <summary>
    /// The tool calls of a turn, run one after another through the host's dispatcher: only a tool the model was offered,
    /// each within the turn's budget of calls, none run again past the budget of repeats, a call that needs approval run
    /// only once the host's broker brings a person's approval (their time stops the turn's clock), and every call
    /// answered, run or not, so the model and the history know what happened. The answers of a round are kept as they
    /// come: a round cut short says what ran, what was cut while it ran, and what never started.
    /// </summary>
    internal sealed class IntelligenceAgentCalls
    {
        #region Constants

        private const string NOT_STARTED = "not run: the turn ended first";

        private const string CUT_WHILE_RUNNING = "the turn ended while this call ran: what it did is not known";

        #endregion

        #region Fields

        private readonly IntelligenceAgentSessionOptions m_options;
        private readonly IIntelligenceToolDispatcher m_dispatcher;
        private readonly string m_sessionId;
        private readonly IntelligenceAgentClock m_clock;
        private readonly Action<IntelligenceAgentEventKind, string?, string?, string?, IntelligenceToolResult?, IntelligenceUsage?, double?, bool?> m_emit;
        private readonly Dictionary<string, int> m_seen = new(StringComparer.Ordinal);
        private readonly Dictionary<string, IntelligenceToolResultPart> m_answers = new(StringComparer.Ordinal);
        private string? m_running;
        private int m_run;

        #endregion

        #region Constructors

        public IntelligenceAgentCalls(IntelligenceAgentSessionOptions options, IIntelligenceToolDispatcher dispatcher, string sessionId, IntelligenceAgentClock clock,
            Action<IntelligenceAgentEventKind, string?, string?, string?, IntelligenceToolResult?, IntelligenceUsage?, double?, bool?> emit)
        {
            m_options = options;
            m_dispatcher = dispatcher;
            m_sessionId = sessionId;
            m_clock = clock;
            m_emit = emit;
        }

        #endregion

        #region Functions

        /// <summary>
        /// Runs the calls of one of the model's messages.
        /// </summary>
        /// <param name="calls">The calls, in the model's order.</param>
        /// <param name="offered">The tools the model was offered in the request it answered.</param>
        /// <param name="unsound">The calls whose arguments were not a JSON object: refused, never run.</param>
        /// <param name="token">Ends the round.</param>
        /// <returns>The tools' message, and why the turn must end, when it must.</returns>
        public async Task<(IntelligenceMessage Message, string? Ending)> RunAsync(IReadOnlyList<IntelligenceToolCallPart> calls, IReadOnlySet<string> offered,
            IReadOnlySet<string> unsound, CancellationToken token)
        {
            m_answers.Clear();
            var repeats = 0;
            string? ending = null;
            foreach (var call in calls)
            {
                token.ThrowIfCancellationRequested();
                m_emit(IntelligenceAgentEventKind.ToolProposed, null, call.Name, call.CallId, null, null, null, null);
                if (!offered.Contains(call.Name))
                {
                    NotRun(call, IntelligenceToolStatus.NotAvailable, $"there is no tool '{call.Name}' among those offered");
                    continue;
                }

                if (m_run >= m_options.Budget.MaximumToolCalls)
                {
                    ending = $"the turn reached its limit of {m_options.Budget.MaximumToolCalls} tool calls";
                    NotRun(call, IntelligenceToolStatus.Refused, $"not run: {ending}");
                    continue;
                }

                if (unsound.Contains(call.CallId) || !TryParse(call.Arguments, out var arguments))
                {
                    NotRun(call, IntelligenceToolStatus.InvalidArguments, "the arguments are not a JSON object");
                    continue;
                }

                using (arguments)
                {
                    var key = call.Name + "\n" + JsonSerializer.Serialize(arguments.RootElement);
                    m_seen[key] = m_seen.TryGetValue(key, out var times) ? times + 1 : 1;
                    if (m_seen[key] > m_options.Budget.MaximumIdenticalCalls)
                    {
                        repeats++;
                        NotRun(call, IntelligenceToolStatus.Refused, $"not run: this call, with these arguments, already ran {m_options.Budget.MaximumIdenticalCalls} time(s) in this turn");
                        continue;
                    }

                    m_run++;
                    m_running = call.CallId;
                    var result = await RunAsync(call, arguments.RootElement, token).ConfigureAwait(false);
                    m_running = null;
                    m_emit(IntelligenceAgentEventKind.ToolCompleted, result.Message, call.Name, call.CallId, result, null, null, null);
                    m_answers[call.CallId] = Answer(call, result);
                }
            }

            // A round of nothing but repeats makes no progress: the turn stops and says so.
            if (ending is null && repeats == calls.Count)
                ending = "the model repeated its calls without progress";

            return (IntelligenceMessage.Tools(calls.Select(call => m_answers[call.CallId]).ToArray()), ending);
        }

        /// <summary>
        /// The answers of a round the turn cut short: what ran says what it gave, the call cut while it ran says its effect
        /// is not known, and a call never started says so.
        /// </summary>
        /// <param name="calls">The round's calls.</param>
        /// <returns>The tools' message.</returns>
        public IntelligenceMessage Close(IReadOnlyList<IntelligenceToolCallPart> calls)
        {
            return IntelligenceMessage.Tools(calls.Select(call => m_answers.TryGetValue(call.CallId, out var answer)
                ? answer
                : new IntelligenceToolResultPart(call.CallId, string.Equals(call.CallId, m_running, StringComparison.Ordinal) ? CUT_WHILE_RUNNING : NOT_STARTED, isError: true)).ToArray());
        }

        private async Task<IntelligenceToolResult> RunAsync(IntelligenceToolCallPart call, JsonElement arguments, CancellationToken token)
        {
            var progress = new Progress(step => m_emit(IntelligenceAgentEventKind.ToolProgress, step.Words, call.Name, call.CallId, null, null, step.Share, null));
            m_emit(IntelligenceAgentEventKind.ToolStarted, null, call.Name, call.CallId, null, null, null, null);
            var result = await m_dispatcher.InvokeAsync(Invocation(call, arguments, progress, null), token).AsTask().WaitAsync(token).ConfigureAwait(false);
            if (result.Status != IntelligenceToolStatus.ApprovalRequired || m_options.Approvals is null)
                return result;

            var proposal = new IntelligenceApprovalRequest { SessionId = m_sessionId, CallId = call.CallId, ToolName = call.Name, Arguments = call.Arguments, Reason = result.Message };
            m_emit(IntelligenceAgentEventKind.ApprovalRequested, proposal.Reason, call.Name, call.CallId, null, null, null, null);

            // A person's time is theirs: the turn's clock stands while they decide; the turn can still be cancelled.
            IntelligenceToolApproval? approval;
            m_clock.Pause();
            try
            {
                approval = await m_options.Approvals.AskAsync(proposal, m_clock.Outer).AsTask().WaitAsync(m_clock.Outer).ConfigureAwait(false);
            }
            finally
            {
                m_clock.Resume();
            }

            // An approval answers this proposal alone.
            var isApproved = approval is not null && string.Equals(approval.ProposalId, proposal.ProposalId, StringComparison.Ordinal);
            m_emit(IntelligenceAgentEventKind.ApprovalResolved, null, call.Name, call.CallId, null, null, null, isApproved);
            if (!isApproved)
                return IntelligenceToolResult.Ended(IntelligenceToolStatus.Refused, "the person did not approve the call");

            // The policy decides again, now with the approval: it may still refuse.
            token.ThrowIfCancellationRequested();
            return await m_dispatcher.InvokeAsync(Invocation(call, arguments, progress, approval), token).AsTask().WaitAsync(token).ConfigureAwait(false);
        }

        private IntelligenceToolInvocation Invocation(IntelligenceToolCallPart call, JsonElement arguments, IProgress<IntelligenceToolStep> progress, IntelligenceToolApproval? approval)
        {
            return new IntelligenceToolInvocation(call.Name, arguments)
            {
                CallId = call.CallId, Origin = m_options.Origin, SessionId = m_sessionId, Principal = m_options.Principal, Progress = progress, Approval = approval
            };
        }

        // A call not run is answered and ended in the events too, so nothing waits on it; the model reads it as it reads
        // a call the dispatcher refused.
        private void NotRun(IntelligenceToolCallPart call, IntelligenceToolStatus status, string why)
        {
            var result = IntelligenceToolResult.Ended(status, why);
            m_emit(IntelligenceAgentEventKind.ToolCompleted, why, call.Name, call.CallId, result, null, null, null);
            m_answers[call.CallId] = Answer(call, result);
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

        // Arguments a third party's provider let through unread: none is an empty object, and what is not JSON is refused.
        private static bool TryParse(string arguments, [NotNullWhen(true)] out JsonDocument? document)
        {
            try
            {
                document = JsonDocument.Parse(string.IsNullOrWhiteSpace(arguments) ? "{}" : arguments);
                return true;
            }
            catch (JsonException)
            {
                document = null;
                return false;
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
