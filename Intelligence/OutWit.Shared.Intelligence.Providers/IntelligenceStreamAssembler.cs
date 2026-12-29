using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using OutWit.Shared.Intelligence.Providers.Model;
using OutWit.Shared.Intelligence.Providers.Utils;

namespace OutWit.Shared.Intelligence.Providers
{
    /// <summary>
    /// Builds a streamed answer's events and, at its end, the response they make: text and tool calls in the order they
    /// came, each call whole only when its arguments, gathered from every fragment, parse as a JSON object. A call that
    /// never became whole is left out of the response, whose stop is then <see cref="IntelligenceConversationStopKind.Incomplete"/>:
    /// a cut-off call is never handed on to be run.
    /// </summary>
    public sealed class IntelligenceStreamAssembler
    {
        #region Fields

        private readonly string m_requestId;

        private readonly List<object> m_order = [];

        private readonly Dictionary<string, Call> m_calls = new(StringComparer.Ordinal);

        private StringBuilder? m_text;

        private IntelligenceUsage m_usage = new();

        private long m_sequence;

        private bool m_isEnded;

        #endregion

        #region Constructors

        /// <summary>
        /// Starts assembling the answer to one request.
        /// </summary>
        /// <param name="requestId">The request's correlation id.</param>
        public IntelligenceStreamAssembler(string requestId)
        {
            m_requestId = requestId ?? string.Empty;
        }

        #endregion

        #region Functions

        /// <summary>The server loads the model first; said before the answer began.</summary>
        /// <returns>The event.</returns>
        public IntelligenceStreamEvent ModelLoading()
        {
            return Event(IntelligenceStreamEventKind.ModelLoading);
        }

        /// <summary>The answer began.</summary>
        /// <returns>The event.</returns>
        public IntelligenceStreamEvent Started()
        {
            return Event(IntelligenceStreamEventKind.Started);
        }

        /// <summary>
        /// More of the answer's text.
        /// </summary>
        /// <param name="delta">The text.</param>
        /// <returns>The event; null for no text.</returns>
        public IntelligenceStreamEvent? Text(string? delta)
        {
            if (string.IsNullOrEmpty(delta))
                return null;

            if (m_text is null)
            {
                m_text = new StringBuilder();
                m_order.Add(m_text);
            }

            m_text.Append(delta);
            return Event(IntelligenceStreamEventKind.TextDelta, text: delta);
        }

        /// <summary>
        /// A tool call began.
        /// </summary>
        /// <param name="callId">The provider's id of the call.</param>
        /// <param name="name">The tool's name.</param>
        /// <returns>The event; null for a call already begun.</returns>
        public IntelligenceStreamEvent? CallStarted(string callId, string name)
        {
            if (string.IsNullOrEmpty(callId) || m_calls.ContainsKey(callId))
                return null;

            var call = new Call(callId, name ?? string.Empty);
            m_calls[callId] = call;
            m_order.Add(call);
            m_text = null;
            return Event(IntelligenceStreamEventKind.ToolCallStarted, callId: callId, toolName: call.Name);
        }

        /// <summary>
        /// More of a tool call's arguments.
        /// </summary>
        /// <param name="callId">The call.</param>
        /// <param name="delta">The fragment of JSON text.</param>
        /// <returns>The event; null for a call not begun or no text.</returns>
        public IntelligenceStreamEvent? Arguments(string callId, string? delta)
        {
            if (string.IsNullOrEmpty(delta) || !m_calls.TryGetValue(callId, out var call))
                return null;

            call.Arguments.Append(delta);
            return Event(IntelligenceStreamEventKind.ToolArgumentsDelta, text: delta, callId: callId);
        }

        /// <summary>
        /// The name of a call that began without one: some servers send it in a later fragment than the call's id.
        /// </summary>
        /// <param name="callId">The call.</param>
        /// <param name="name">Its name.</param>
        /// <returns>Whether the call took the name: one begun, not ended and without a name yet.</returns>
        public bool CallNamed(string callId, string name)
        {
            if (string.IsNullOrEmpty(name) || !m_calls.TryGetValue(callId, out var call) || call.IsEnded || call.Name.Length > 0)
                return false;

            call.Name = name;
            return true;
        }

        /// <summary>
        /// The text being gathered ends here: what comes next, text included, starts a part of its own. A provider marks
        /// where something it keeps apart from the parts (a thinking block) stood.
        /// </summary>
        /// <returns>How many parts came before.</returns>
        public int Break()
        {
            m_text = null;
            return m_order.Count;
        }

        /// <summary>
        /// A tool call's arguments ended.
        /// </summary>
        /// <param name="callId">The call.</param>
        /// <returns>The completion; null when the arguments are not whole, or the call was not begun.</returns>
        public IntelligenceStreamEvent? CallEnded(string callId)
        {
            if (!m_calls.TryGetValue(callId, out var call) || call.IsEnded)
                return null;

            var arguments = End(call);
            return call.IsWhole ? Event(IntelligenceStreamEventKind.ToolCallCompleted, text: arguments, callId: callId, toolName: call.Name) : null;
        }

        /// <summary>
        /// The service cut a tool call off: it is not whole, whatever its arguments look like, and is left out of the
        /// response. A call cut off before its first argument is not one without arguments.
        /// </summary>
        /// <param name="callId">The call.</param>
        public void CallBroken(string callId)
        {
            if (m_calls.TryGetValue(callId, out var call) && !call.IsEnded)
                call.IsEnded = true;
        }

        /// <summary>
        /// The tokens counted so far; what is not counted stays as it was.
        /// </summary>
        /// <param name="usage">The counts.</param>
        /// <returns>The event.</returns>
        public IntelligenceStreamEvent Usage(IntelligenceUsage usage)
        {
            m_usage = new IntelligenceUsage
            {
                InputTokens = usage.InputTokens ?? m_usage.InputTokens, OutputTokens = usage.OutputTokens ?? m_usage.OutputTokens,
                CachedInputTokens = usage.CachedInputTokens ?? m_usage.CachedInputTokens, CacheWriteInputTokens = usage.CacheWriteInputTokens ?? m_usage.CacheWriteInputTokens,
                ReasoningTokens = usage.ReasoningTokens ?? m_usage.ReasoningTokens
            };
            return Event(IntelligenceStreamEventKind.UsageUpdated, usage: m_usage.Clone());
        }

        /// <summary>
        /// Every tool call not yet ended ends now: the completions of those that are whole.
        /// </summary>
        /// <returns>The completions, in the order the calls began.</returns>
        public IReadOnlyList<IntelligenceStreamEvent> EndCalls()
        {
            var ended = new List<IntelligenceStreamEvent>();
            foreach (var call in m_order.OfType<Call>().Where(call => !call.IsEnded).ToList())
            {
                if (CallEnded(call.Id) is { } completed)
                    ended.Add(completed);
            }

            return ended;
        }

        /// <summary>
        /// The answer ended: the response it makes. A call not yet ended is ended without an event of its own; a reader
        /// that wants their completions calls <see cref="EndCalls"/> first.
        /// </summary>
        /// <param name="stop">Why the model stopped, as the service said it.</param>
        /// <param name="modelId">The model that answered.</param>
        /// <param name="continuation">What the provider needs back with this message; null when nothing.</param>
        /// <param name="provider">The provider the continuation belongs to.</param>
        /// <returns>The final event.</returns>
        /// <exception cref="InvalidOperationException">The answer already ended.</exception>
        public IntelligenceStreamEvent Completed(IntelligenceConversationStopKind stop, string modelId, string? continuation = null, string? provider = null)
        {
            End();

            // A call never ended is ended now; one not whole is left out, and the answer is incomplete.
            foreach (var call in m_calls.Values.Where(call => !call.IsEnded))
                End(call);

            var isBroken = m_calls.Values.Any(call => !call.IsWhole);
            var parts = new List<IntelligencePart>();
            foreach (var item in m_order)
            {
                if (item is StringBuilder text)
                    parts.Add(new IntelligenceTextPart(text.ToString()));
                else if (item is Call { IsWhole: true } call)
                    parts.Add(new IntelligenceToolCallPart(call.Id, call.Name, call.Arguments.Length == 0 ? "{}" : call.Arguments.ToString()));
            }

            var response = new IntelligenceConversationResponse
            {
                Message = new IntelligenceMessage { Role = IntelligenceRole.Assistant, Parts = parts, Continuation = continuation, ContinuationProvider = continuation is null ? null : provider },
                Stop = isBroken ? IntelligenceConversationStopKind.Incomplete : stop,
                ModelId = modelId ?? string.Empty,
                Usage = m_usage.Clone()
            };
            return Event(IntelligenceStreamEventKind.Completed, response: response);
        }

        /// <summary>
        /// The answer broke off.
        /// </summary>
        /// <param name="error">Why; null when what came could not be read.</param>
        /// <returns>The final event.</returns>
        /// <exception cref="InvalidOperationException">The answer already ended.</exception>
        public IntelligenceStreamEvent Failed(IntelligenceTransportErrorCode? error)
        {
            End();
            return Event(IntelligenceStreamEventKind.Failed, error: error);
        }

        // A call's arguments ended: whether they are whole, and what they are.
        private static string End(Call call)
        {
            call.IsEnded = true;
            var arguments = call.Arguments.Length == 0 ? "{}" : call.Arguments.ToString();
            call.IsWhole = IntelligenceConversationCheck.IsWholeArguments(arguments);
            return arguments;
        }

        private void End()
        {
            if (m_isEnded)
                throw new InvalidOperationException("the answer already ended");

            m_isEnded = true;
        }

        private IntelligenceStreamEvent Event(IntelligenceStreamEventKind kind, string? text = null, string? callId = null, string? toolName = null,
            IntelligenceUsage? usage = null, IntelligenceConversationResponse? response = null, IntelligenceTransportErrorCode? error = null)
        {
            return new IntelligenceStreamEvent
            {
                RequestId = m_requestId, Sequence = m_sequence++, Kind = kind, Text = text, CallId = callId, ToolName = toolName,
                Usage = usage, Response = response, Error = error
            };
        }

        #endregion

        #region Properties

        /// <summary>
        /// Whether the answer ended, completed or failed.
        /// </summary>
        public bool IsEnded => m_isEnded;

        #endregion

        #region Nested

        private sealed class Call(string id, string name)
        {
            public string Id { get; } = id;

            public string Name { get; set; } = name;

            public StringBuilder Arguments { get; } = new();

            public bool IsEnded { get; set; }

            public bool IsWhole { get; set; }
        }

        #endregion
    }
}
