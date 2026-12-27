using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using OutWit.Shared.Intelligence.Agent.Model;
using OutWit.Shared.Intelligence.Clock;
using OutWit.Shared.Intelligence.Providers.Model;
using OutWit.Shared.Intelligence.Tools.Interfaces;
using OutWit.Shared.Intelligence.Tools.Model;

namespace OutWit.Shared.Intelligence.Agent
{
    /// <summary>
    /// The tool calls of a turn, run one after another through the host's dispatcher: only a tool the model was offered,
    /// each within the turn's budget of calls, none run again past the budget of repeats, a call that needs approval run
    /// only once the host's broker brings a person's approval (their time stops the turn's clock), a question to the person put
    /// through the host's broker for those, and every call
    /// answered, run or not, so the model and the history know what happened. The answers of a round are kept as they
    /// come: a round cut short says what ran, what was cut while it ran, and what never started, and every call proposed in
    /// the events ends in one there too. A call the turn stopped waiting for goes on until its tool returns, and the next
    /// call of the session waits for it.
    /// </summary>
    internal sealed class IntelligenceAgentCalls
    {
        #region Constants

        private const string NOT_STARTED = "not run: the turn ended first";

        private const string CUT_WHILE_RUNNING = "the turn ended while this call ran: what it did is not known";

        #endregion

        #region Fields

        private readonly IntelligenceAgentSessionOptions m_options;
        private readonly IntelligenceAgentOffer m_offer;
        private readonly IIntelligenceToolDispatcher m_dispatcher;
        private readonly IntelligenceAgentOperations m_operations;
        private readonly string m_sessionId;
        private readonly PausableClock m_clock;
        private readonly IntelligenceAgentTurnEvents m_events;
        private readonly IntelligenceAgentQuestions? m_questions;
        private readonly Dictionary<string, int> m_seen = new(StringComparer.Ordinal);
        private readonly Dictionary<string, IntelligenceToolResultPart> m_answers = new(StringComparer.Ordinal);
        private readonly List<IntelligenceToolCallPart> m_open = [];
        private readonly List<IntelligenceTurnCall> m_ended = [];
        private string? m_running;
        private int m_run;

        #endregion

        #region Constructors

        public IntelligenceAgentCalls(IntelligenceAgentSessionOptions options, IntelligenceAgentOffer offer, IIntelligenceToolDispatcher dispatcher, IntelligenceAgentOperations operations,
            string sessionId, PausableClock clock, IntelligenceAgentTurnEvents events, IntelligenceAgentQuestions? questions)
        {
            m_options = options;
            m_offer = offer;
            m_dispatcher = dispatcher;
            m_operations = operations;
            m_sessionId = sessionId;
            m_clock = clock;
            m_events = events;
            m_questions = questions;
        }

        #endregion

        #region Functions

        /// <summary>
        /// Runs the calls of one of the model's messages.
        /// </summary>
        /// <param name="calls">The calls, in the model's order.</param>
        /// <param name="unsound">The calls whose arguments were not a JSON object: refused, never run.</param>
        /// <param name="token">Ends the round.</param>
        /// <returns>The tools' message, and why the turn must end, when it must.</returns>
        public async Task<(IntelligenceMessage Message, IntelligenceAgentEnding? Ending)> RunAsync(IReadOnlyList<IntelligenceToolCallPart> calls, IReadOnlySet<string> unsound,
            CancellationToken token)
        {
            m_answers.Clear();
            var repeats = 0;
            IntelligenceAgentEnding? ending = null;
            foreach (var call in calls)
            {
                token.ThrowIfCancellationRequested();
                m_open.Add(call);
                m_events.Tell(IntelligenceAgentEventKind.ToolProposed, call);
                if (m_offer.WhyNot(call.Name) is { } why)
                {
                    NotRun(call, IntelligenceToolStatus.NotAvailable, why, IntelligenceAgentToolCode.NOT_OFFERED);
                    continue;
                }

                if (m_run >= m_options.Budget.MaximumToolCalls)
                {
                    ending = new(IntelligenceTurnEnding.ToolCallsSpent, $"the turn reached its limit of {m_options.Budget.MaximumToolCalls} tool calls");
                    NotRun(call, IntelligenceToolStatus.Refused, $"not run: {ending.Words}", IntelligenceAgentToolCode.CALL_LIMIT);
                    continue;
                }

                if (unsound.Contains(call.CallId) || !TryParse(call.Arguments, out var arguments))
                {
                    NotRun(call, IntelligenceToolStatus.InvalidArguments, "the arguments are not a JSON object", IntelligenceAgentToolCode.UNREADABLE_ARGUMENTS);
                    continue;
                }

                using (arguments)
                {
                    var key = call.Name + "\n" + Canonical(arguments.RootElement);
                    m_seen[key] = m_seen.TryGetValue(key, out var times) ? times + 1 : 1;
                    if (m_seen[key] > m_options.Budget.MaximumIdenticalCalls)
                    {
                        repeats++;
                        NotRun(call, IntelligenceToolStatus.Refused,
                            $"not run: this call, with these arguments, already ran {m_options.Budget.MaximumIdenticalCalls} time(s) in this turn", IntelligenceAgentToolCode.REPEATED);
                        continue;
                    }

                    m_run++;
                    var result = m_questions is not null && m_offer.IsQuestion(call.Name)
                        ? await m_questions.AskAsync(call, arguments.RootElement).ConfigureAwait(false)
                        : await RunAsync(call, arguments.RootElement, token).ConfigureAwait(false);
                    Completed(call, result, Answer(call, result));
                }
            }

            // A round of nothing but repeats makes no progress: the turn stops and says so.
            if (ending is null && repeats == calls.Count)
                ending = new(IntelligenceTurnEnding.NoProgress, "the model repeated its calls without progress");

            return (IntelligenceMessage.Tools(calls.Select(call => m_answers[call.CallId]).ToArray()), ending);
        }

        /// <summary>
        /// Ends in the events every call proposed and not ended: the one cut while it ran with its effect not known, the
        /// others as not run. Their answers are the ones the history keeps.
        /// </summary>
        public void Finish()
        {
            foreach (var call in m_open.ToList())
            {
                var isRunning = string.Equals(call.CallId, m_running, StringComparison.Ordinal);
                var words = isRunning ? CUT_WHILE_RUNNING : NOT_STARTED;
                var result = IntelligenceToolResult.Ended(isRunning ? IntelligenceToolStatus.OutcomeUnknown : IntelligenceToolStatus.Cancelled, words,
                    isRunning ? IntelligenceAgentToolCode.CUT_WHILE_RUNNING : IntelligenceAgentToolCode.NOT_STARTED);
                Completed(call, result, new IntelligenceToolResultPart(call.CallId, words, isError: true));
            }

            m_running = null;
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
            // A call of an earlier turn that its turn stopped waiting for runs to its end before this one starts.
            await m_operations.SettledAsync(token).ConfigureAwait(false);

            var progress = new Progress(step => m_events.Tell(new IntelligenceAgentEvent
            {
                Kind = IntelligenceAgentEventKind.ToolProgress, Text = step.Words, ToolName = call.Name, CallId = call.CallId, Share = step.Share
            }));
            m_events.Tell(IntelligenceAgentEventKind.ToolStarted, call);
            var result = await DispatchAsync(call, arguments, progress, null, token).ConfigureAwait(false);
            if (result.Status != IntelligenceToolStatus.ApprovalRequired || m_options.Approvals is null)
                return result;

            var proposal = new IntelligenceApprovalRequest { SessionId = m_sessionId, CallId = call.CallId, ToolName = call.Name, Arguments = call.Arguments, Reason = result.Message };
            m_events.Tell(IntelligenceAgentEventKind.ApprovalRequested, call, proposal.Reason);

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
            m_events.Tell(new IntelligenceAgentEvent { Kind = IntelligenceAgentEventKind.ApprovalResolved, ToolName = call.Name, CallId = call.CallId, IsApproved = isApproved });
            if (!isApproved)
                return IntelligenceToolResult.Ended(IntelligenceToolStatus.Refused, "the person did not approve the call", IntelligenceAgentToolCode.NOT_APPROVED);

            // The policy decides again, now with the approval: it may still refuse.
            token.ThrowIfCancellationRequested();
            return await DispatchAsync(call, arguments, progress, approval, token).ConfigureAwait(false);
        }

        // While the dispatcher has the call, its effect is not known if the turn ends; the call is followed until it returns,
        // even after the turn stopped waiting for it. A tool with a limit of its own spends that, not the turn's time.
        private async Task<IntelligenceToolResult> DispatchAsync(IntelligenceToolCallPart call, JsonElement arguments, IProgress<IntelligenceToolStep> progress,
            IntelligenceToolApproval? approval, CancellationToken token)
        {
            using var time = new IntelligenceAgentCallTime(m_clock, m_offer.LimitOf(call.Name));
            var invocation = new IntelligenceToolInvocation(call.Name, arguments)
            {
                CallId = call.CallId, Origin = m_options.Origin, SessionId = m_sessionId, Principal = m_options.Principal, Progress = progress, Approval = approval,
                PersonTime = time.Person
            };
            m_running = call.CallId;
            var dispatched = m_operations.Track(m_dispatcher.InvokeAsync(invocation, token).AsTask());
            var result = await dispatched.WaitAsync(token).ConfigureAwait(false);
            m_running = null;
            return result;
        }

        private void Completed(IntelligenceToolCallPart call, IntelligenceToolResult result, IntelligenceToolResultPart answer)
        {
            m_open.Remove(call);
            m_ended.Add(new IntelligenceTurnCall { CallId = call.CallId, Name = call.Name, Arguments = call.Arguments, Result = result });
            m_events.Tell(new IntelligenceAgentEvent
            {
                Kind = IntelligenceAgentEventKind.ToolCompleted, Text = result.Message, ToolName = call.Name, CallId = call.CallId, Result = result
            });
            m_answers[call.CallId] = answer;
        }

        // A call not run is answered and ended in the events too, so nothing waits on it; the model reads it as it reads
        // a call the dispatcher refused.
        private void NotRun(IntelligenceToolCallPart call, IntelligenceToolStatus status, string why, string code)
        {
            var result = IntelligenceToolResult.Ended(status, why, code);
            Completed(call, result, Answer(call, result));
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

        // Arguments as one text whatever the order of their members, a member sent as null being one not sent: the same
        // call said another way is the same call.
        private static string Canonical(JsonElement arguments)
        {
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream))
                WriteCanonical(writer, arguments);

            return Encoding.UTF8.GetString(stream.ToArray());
        }

        private static void WriteCanonical(Utf8JsonWriter writer, JsonElement value)
        {
            switch (value.ValueKind)
            {
                case JsonValueKind.Object:
                    writer.WriteStartObject();
                    foreach (var member in value.EnumerateObject().Where(member => member.Value.ValueKind != JsonValueKind.Null).OrderBy(member => member.Name, StringComparer.Ordinal))
                    {
                        writer.WritePropertyName(member.Name);
                        WriteCanonical(writer, member.Value);
                    }

                    writer.WriteEndObject();
                    break;

                case JsonValueKind.Array:
                    writer.WriteStartArray();
                    foreach (var item in value.EnumerateArray())
                        WriteCanonical(writer, item);

                    writer.WriteEndArray();
                    break;

                default:
                    value.WriteTo(writer);
                    break;
            }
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

        #region Properties

        /// <summary>
        /// The calls of the turn that ended, in order, those not run included.
        /// </summary>
        public IReadOnlyList<IntelligenceTurnCall> Ended => m_ended;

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
