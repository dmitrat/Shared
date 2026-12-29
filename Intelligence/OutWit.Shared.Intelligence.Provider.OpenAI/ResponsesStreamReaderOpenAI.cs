using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using OutWit.Shared.Intelligence.Http;
using OutWit.Shared.Intelligence.Providers;
using OutWit.Shared.Intelligence.Providers.Exceptions;
using OutWit.Shared.Intelligence.Providers.Model;

namespace OutWit.Shared.Intelligence.Provider.OpenAI
{
    /// <summary>
    /// Reads the Responses API's stream into the provider-neutral events. The service accepts a request with HTTP 200 and
    /// may refuse it in the stream's first events: until something of the answer came, a failure is thrown, as a refusal
    /// by status is; after it, it is the stream's last event. A stream that stops without its end is a failure.
    /// </summary>
    internal sealed class ResponsesStreamReaderOpenAI : IAsyncDisposable
    {
        #region Fields

        private readonly HttpAnswer m_answer;

        private readonly IAsyncEnumerator<StreamDataOpenAI> m_data;

        private readonly IntelligenceStreamAssembler m_assembler;

        private readonly string? m_label;

        private readonly ILogger m_logger;

        private readonly JsonArray m_kept = [];

        // By the item's place in the answer: where its part stands, the id of its call, and whether its words came piece by piece.
        private readonly Dictionary<int, int> m_places = [];

        private readonly Dictionary<int, string> m_calls = [];

        private readonly HashSet<int> m_streamed = [];

        private List<IntelligenceStreamEvent> m_begun = [];

        private bool m_isBegun;

        private bool m_isRefused;

        #endregion

        #region Constructors

        private ResponsesStreamReaderOpenAI(HttpAnswer answer, IAsyncEnumerator<StreamDataOpenAI> data, string requestId, string? label, ILogger logger)
        {
            m_answer = answer;
            m_data = data;
            m_assembler = new IntelligenceStreamAssembler(requestId);
            m_label = label;
            m_logger = logger;
        }

        #endregion

        #region Functions

        /// <summary>
        /// Reads a stream up to where its answer begins.
        /// </summary>
        /// <param name="answer">The service's answer; the reader disposes it, also when this fails.</param>
        /// <param name="request">The request it answers.</param>
        /// <param name="transport">The transport it came over, with its limits.</param>
        /// <param name="logger">Takes the code of a refusal.</param>
        /// <param name="cancellationToken">The caller's: a cancelled stream throws, now and later.</param>
        /// <returns>The reader, with the answer begun.</returns>
        /// <exception cref="IntelligenceTransportException">The service refused the request, or the stream broke off before the answer.</exception>
        /// <exception cref="IntelligenceEnvelopeException">What came could not be read.</exception>
        public static async Task<ResponsesStreamReaderOpenAI> BeginAsync(HttpAnswer answer, IntelligenceConversationRequest request, TransportOpenAI transport, ILogger logger,
            CancellationToken cancellationToken)
        {
            ResponsesStreamReaderOpenAI? reader = null;
            try
            {
                var stream = await answer.Response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                var data = StreamDataReaderOpenAI.ReadAsync(stream, answer.Timeout, transport.RequestTimeout, transport.MaximumResponseBytes, cancellationToken);
                reader = new ResponsesStreamReaderOpenAI(answer, data.GetAsyncEnumerator(cancellationToken), request.CorrelationId, request.Label, logger);
                while (!reader.m_isBegun)
                    reader.m_begun = await reader.NextAsync().ConfigureAwait(false);

                return reader;
            }
            catch
            {
                if (reader is not null)
                    await reader.DisposeAsync().ConfigureAwait(false);
                else
                    answer.Dispose();

                throw;
            }
        }

        /// <summary>
        /// The answer's events, ended by one Completed or Failed.
        /// </summary>
        public async IAsyncEnumerable<IntelligenceStreamEvent> ReadAsync()
        {
            var events = m_begun;
            while (true)
            {
                foreach (var item in events)
                    yield return item;

                if (m_assembler.IsEnded)
                    yield break;

                events = await NextAsync().ConfigureAwait(false);
            }
        }

        private async Task<List<IntelligenceStreamEvent>> NextAsync()
        {
            // A stream the service closed without saying that the answer ended is a dropped connection.
            if (!await m_data.MoveNextAsync().ConfigureAwait(false))
                return Broken(IntelligenceTransportErrorCode.Network);

            if (m_data.Current.Error is { } error)
                return Broken(error);

            if (m_data.Current.IsUnreadable)
                return Unreadable();

            try
            {
                using var document = JsonDocument.Parse(m_data.Current.Text);
                return Read(document.RootElement);
            }
            catch (Exception exception) when (exception is JsonException or InvalidOperationException or KeyNotFoundException)
            {
                return Unreadable();
            }
        }

        private List<IntelligenceStreamEvent> Read(JsonElement root)
        {
            var type = ConversationWireOpenAI.String(root, "type");
            switch (type)
            {
                case "error":
                    return Refused(root.TryGetProperty("error", out var said) && said.ValueKind == JsonValueKind.Object ? said : root);

                case "response.failed":
                    return Refused(root.GetProperty("response").TryGetProperty("error", out var failed) ? failed : default);
            }

            // What belongs to the answer names its item, or ends it; anything else says nothing of it, and the list may grow.
            var events = new List<IntelligenceStreamEvent>();
            var isEnd = type is "response.completed" or "response.incomplete";
            var index = root.TryGetProperty("output_index", out var at) && at.TryGetInt32(out var number) ? number : -1;
            if (index < 0 && !isEnd)
                return events;

            if (!m_isBegun)
            {
                m_isBegun = true;
                events.Add(m_assembler.Started());
            }

            switch (type)
            {
                case "response.output_item.added":
                    Begin(events, index, root.GetProperty("item"));
                    break;

                case "response.output_text.delta":
                    m_streamed.Add(index);
                    Add(events, m_assembler.Text(ConversationWireOpenAI.String(root, "delta")));
                    break;

                case "response.refusal.delta":
                    m_isRefused = true;
                    break;

                case "response.function_call_arguments.delta" when m_calls.TryGetValue(index, out var id):
                    m_streamed.Add(index);
                    Add(events, m_assembler.Arguments(id, ConversationWireOpenAI.String(root, "delta")));
                    break;

                case "response.output_item.done":
                    End(events, index, root.GetProperty("item"));
                    break;

                case "response.completed" or "response.incomplete":
                    End(events, root.GetProperty("response"));
                    break;
            }

            return events;
        }

        private void Begin(List<IntelligenceStreamEvent> events, int index, JsonElement item)
        {
            m_places[index] = m_assembler.Break();
            if (ConversationWireOpenAI.String(item, "type") != "function_call")
                return;

            // An id another call of the answer has is replaced: two calls never merge.
            var id = ConversationWireOpenAI.String(item, "call_id") is { Length: > 0 } given && !m_calls.ContainsValue(given) ? given : ConversationWireOpenAI.NewCallId();
            m_calls[index] = id;
            Add(events, m_assembler.CallStarted(id, ConversationWireOpenAI.String(item, "name") ?? string.Empty));
        }

        // An item came whole: what no piece of it brought before is taken from it now.
        private void End(List<IntelligenceStreamEvent> events, int index, JsonElement item)
        {
            if (!m_places.ContainsKey(index))
                Begin(events, index, item);

            switch (ConversationWireOpenAI.String(item, "type"))
            {
                case "message":
                    m_isRefused |= ResponsesWireOpenAI.IsRefusal(item);
                    if (!m_streamed.Contains(index))
                        Add(events, m_assembler.Text(ResponsesWireOpenAI.TextOf(item)));

                    if (ResponsesWireOpenAI.TextOf(item).Length > 0)
                        ResponsesWireOpenAI.Keep(m_kept, m_places[index], item);

                    break;

                case "function_call" when m_calls.TryGetValue(index, out var id):
                    if (ResponsesWireOpenAI.IsCutOff(item))
                    {
                        m_assembler.CallBroken(id);
                        break;
                    }

                    if (!m_streamed.Contains(index))
                        Add(events, m_assembler.Arguments(id, ConversationWireOpenAI.String(item, "arguments")));

                    Add(events, m_assembler.CallEnded(id));
                    break;

                case "reasoning":
                    ResponsesWireOpenAI.Keep(m_kept, m_places[index], item);
                    break;
            }
        }

        // The answer's end. A call whose own end never came was cut off with the answer, whatever came of its arguments.
        private void End(List<IntelligenceStreamEvent> events, JsonElement response)
        {
            events.Add(m_assembler.Usage(ResponsesWireOpenAI.UsageOf(response)));
            foreach (var id in m_calls.Values)
                m_assembler.CallBroken(id);

            var ended = m_assembler.Completed(ResponsesWireOpenAI.StopOf(response, m_isRefused, m_calls.Count > 0), ConversationWireOpenAI.String(response, "model") ?? string.Empty);
            ResponsesWireOpenAI.Carry(ended.Response!, m_kept);
            events.Add(ended);
        }

        private List<IntelligenceStreamEvent> Refused(JsonElement error)
        {
            var failure = FailureOpenAI.Of(m_label, error);
            m_logger.LogInformation("The service refused the request in its stream: {Category}, code {ServiceCode}, parameter {ServiceParameter}",
                failure.Code, failure.ServiceCode, failure.ServiceParameter);
            if (!m_isBegun)
                throw failure;

            return [m_assembler.Failed(failure.Code)];
        }

        private List<IntelligenceStreamEvent> Broken(IntelligenceTransportErrorCode error)
        {
            if (!m_isBegun)
                throw new IntelligenceTransportException(m_label, error);

            return [m_assembler.Failed(error)];
        }

        // An answer that cannot be read is a failure with no transport category.
        private List<IntelligenceStreamEvent> Unreadable()
        {
            if (!m_isBegun)
                throw new IntelligenceEnvelopeException(m_label);

            return [m_assembler.Failed(null)];
        }

        private static void Add(List<IntelligenceStreamEvent> events, IntelligenceStreamEvent? item)
        {
            if (item is not null)
                events.Add(item);
        }

        #endregion

        #region IAsyncDisposable

        /// <inheritdoc />
        public async ValueTask DisposeAsync()
        {
            await m_data.DisposeAsync().ConfigureAwait(false);
            m_answer.Dispose();
        }

        #endregion
    }
}
