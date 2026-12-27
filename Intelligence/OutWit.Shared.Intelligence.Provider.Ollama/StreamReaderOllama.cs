using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using OutWit.Shared.Intelligence.Http;
using OutWit.Shared.Intelligence.Providers;
using OutWit.Shared.Intelligence.Providers.Model;

namespace OutWit.Shared.Intelligence.Provider.Ollama
{
    /// <summary>
    /// Reads the server's stream, a JSON object a line, into the provider-neutral events: text as it comes, tool calls whole,
    /// the thinking gathered for the model alone, the tokens and the end. A stream that stops before the model said it
    /// finished is a failure; a line or a stream over its bound is one too.
    /// </summary>
    internal sealed class StreamReaderOllama
    {
        #region Constants

        private const int MAXIMUM_LINE = 4 * 1024 * 1024;

        #endregion

        #region Fields

        private readonly IntelligenceStreamAssembler m_assembler;

        private readonly int m_limit;

        private readonly StringBuilder m_thinking = new();

        private readonly List<string> m_calls = [];

        #endregion

        #region Constructors

        /// <summary>
        /// Creates a reader of one answer.
        /// </summary>
        /// <param name="assembler">Builds the events and the response.</param>
        /// <param name="limit">The output limit the request set.</param>
        public StreamReaderOllama(IntelligenceStreamAssembler assembler, int limit)
        {
            m_assembler = assembler;
            m_limit = limit;
        }

        #endregion

        #region Functions

        /// <summary>
        /// The events of a stream, ended by one Completed or Failed.
        /// </summary>
        /// <param name="stream">The answer's body.</param>
        /// <param name="idle">Cancelled when no line comes in time: reset after each line.</param>
        /// <param name="idleTime">How long the stream may be silent.</param>
        /// <param name="maximumBytes">The bound on the whole stream.</param>
        /// <param name="cancellationToken">The caller's: a cancelled stream throws.</param>
        public async IAsyncEnumerable<IntelligenceStreamEvent> ReadAsync(Stream stream, CancellationTokenSource idle, TimeSpan idleTime, int maximumBytes,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            yield return m_assembler.Started();

            using var reader = new StreamReader(stream, Encoding.UTF8);
            var lines = new HttpLines(reader, MAXIMUM_LINE);
            long read = 0;
            while (!m_assembler.IsEnded)
            {
                string? line = null;
                IntelligenceTransportErrorCode? broken = null;
                var isTooLong = false;
                try
                {
                    idle.CancelAfter(idleTime);
                    line = await lines.ReadLineAsync(idle.Token).ConfigureAwait(false);

                    // The time the caller takes with an event is not the stream's silence.
                    idle.CancelAfter(Timeout.InfiniteTimeSpan);
                    broken = line is null ? IntelligenceTransportErrorCode.Network : null;
                }
                catch (InvalidDataException)
                {
                    isTooLong = true;
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    broken = IntelligenceTransportErrorCode.Timeout;
                }
                catch (IOException)
                {
                    broken = IntelligenceTransportErrorCode.Network;
                }

                if (broken is { } error)
                {
                    yield return m_assembler.Failed(error);
                    yield break;
                }

                read += line is null ? 0 : Encoding.UTF8.GetByteCount(line) + 1;
                foreach (var item in isTooLong || read > maximumBytes ? [m_assembler.Failed(null)] : Events(line!))
                    yield return item;
            }
        }

        // What a line says; one that cannot be read is a failure with no transport category.
        private List<IntelligenceStreamEvent> Events(string line)
        {
            var events = new List<IntelligenceStreamEvent>();
            if (string.IsNullOrWhiteSpace(line))
                return events;

            try
            {
                using var document = JsonDocument.Parse(line);
                Chunk(events, document.RootElement);
            }
            catch (Exception exception) when (exception is JsonException or InvalidOperationException or KeyNotFoundException)
            {
                events.Add(m_assembler.Failed(null));
            }

            return events;
        }

        private void Chunk(List<IntelligenceStreamEvent> events, JsonElement root)
        {
            // An error once the answer began is the server's own: the request it had taken.
            if (root.TryGetProperty("error", out _))
            {
                events.Add(m_assembler.Failed(IntelligenceTransportErrorCode.Unavailable));
                return;
            }

            if (root.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.Object)
            {
                m_thinking.Append(ConversationWireOllama.String(message, "thinking"));
                Add(events, m_assembler.Text(ConversationWireOllama.String(message, "content")));
                foreach (var (id, name, arguments) in ConversationWireOllama.Calls(message, m_calls))
                {
                    m_calls.Add(id);
                    Add(events, m_assembler.CallStarted(id, name));
                    Add(events, m_assembler.Arguments(id, arguments));
                    Add(events, m_assembler.CallEnded(id));
                }
            }

            if (!root.TryGetProperty("done", out var done) || done.ValueKind != JsonValueKind.True)
                return;

            var usage = ConversationWireOllama.UsageOf(root);
            events.Add(m_assembler.Usage(usage));
            events.Add(m_assembler.Completed(ConversationWireOllama.StopOf(ConversationWireOllama.String(root, "done_reason"), m_calls.Count > 0, usage, m_limit),
                ConversationWireOllama.String(root, "model") ?? string.Empty, m_thinking.Length == 0 ? null : m_thinking.ToString(), IntelligenceProviderOllama.PROVIDER_KEY));
        }

        private static void Add(List<IntelligenceStreamEvent> events, IntelligenceStreamEvent? item)
        {
            if (item is not null)
                events.Add(item);
        }

        #endregion
    }
}
