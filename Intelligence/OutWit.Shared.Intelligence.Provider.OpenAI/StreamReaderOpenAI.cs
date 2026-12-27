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

namespace OutWit.Shared.Intelligence.Provider.OpenAI
{
    /// <summary>
    /// Reads Chat Completions' server-sent events into the provider-neutral events: text as it comes, each tool call
    /// begun by its index and gathered fragment by fragment, the tokens, and the end. A stream that stops before the
    /// model said it finished is a failure; a line or a stream over its bound is one too.
    /// </summary>
    internal static class StreamReaderOpenAI
    {
        #region Constants

        private const string DATA = "data:";

        private const string DONE = "[DONE]";

        private const int MAXIMUM_LINE = 4 * 1024 * 1024;

        #endregion

        #region Functions

        /// <summary>
        /// The events of a stream, ended by one Completed or Failed.
        /// </summary>
        /// <param name="stream">The answer's body.</param>
        /// <param name="assembler">Builds the events and the response.</param>
        /// <param name="idle">Cancelled when no line comes in time: reset after each line.</param>
        /// <param name="idleTime">How long a stream may be silent.</param>
        /// <param name="maximumBytes">The bound on the whole stream.</param>
        /// <param name="cancellationToken">The caller's: a cancelled stream throws.</param>
        public static async IAsyncEnumerable<IntelligenceStreamEvent> ReadAsync(Stream stream, IntelligenceStreamAssembler assembler, CancellationTokenSource idle,
            TimeSpan idleTime, int maximumBytes, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            yield return assembler.Started();

            using var reader = new StreamReader(stream, Encoding.UTF8);
            var lines = new HttpLines(reader, MAXIMUM_LINE);
            var calls = new Dictionary<int, string>();
            string? finish = null;
            var model = string.Empty;
            var isRefused = false;
            long read = 0;
            while (true)
            {
                string? line;
                IntelligenceTransportErrorCode? broken = null;
                var isTooLong = false;
                try
                {
                    idle.CancelAfter(idleTime);
                    line = await lines.ReadLineAsync(idle.Token).ConfigureAwait(false);

                    // The time the caller takes with an event is not the stream's silence.
                    idle.CancelAfter(Timeout.InfiniteTimeSpan);
                }
                catch (InvalidDataException)
                {
                    // A line over its bound is refused before it is held whole.
                    line = null;
                    isTooLong = true;
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    line = null;
                    broken = IntelligenceTransportErrorCode.Timeout;
                }
                catch (IOException)
                {
                    line = null;
                    broken = IntelligenceTransportErrorCode.Network;
                }

                if (broken is { } error)
                {
                    yield return assembler.Failed(error);
                    yield break;
                }

                if (isTooLong)
                {
                    yield return Unreadable(assembler);
                    yield break;
                }

                if (line is null)
                {
                    // The service closed the stream: an end only when the model had said it finished.
                    foreach (var last in finish is null ? [assembler.Failed(IntelligenceTransportErrorCode.Network)] : End(assembler, finish, model, isRefused))
                        yield return last;

                    yield break;
                }

                // The bound is on what came over the wire: the line's bytes and its end.
                read += Encoding.UTF8.GetByteCount(line) + 1;
                if (read > maximumBytes)
                {
                    yield return Unreadable(assembler);
                    yield break;
                }

                if (!line.StartsWith(DATA, StringComparison.Ordinal))
                    continue;

                var data = line.Substring(DATA.Length).Trim();
                if (data == DONE)
                {
                    foreach (var last in finish is null ? [assembler.Failed(IntelligenceTransportErrorCode.Network)] : End(assembler, finish, model, isRefused))
                        yield return last;

                    yield break;
                }

                List<IntelligenceStreamEvent>? events;
                try
                {
                    events = Chunk(data, assembler, calls, ref finish, ref model, ref isRefused);
                }
                catch (Exception exception) when (exception is JsonException or InvalidOperationException or KeyNotFoundException)
                {
                    events = null;
                }

                if (events is null)
                {
                    yield return Unreadable(assembler);
                    yield break;
                }

                foreach (var item in events)
                {
                    yield return item;
                    if (item.Kind == IntelligenceStreamEventKind.Failed)
                        yield break;
                }
            }
        }

        private static List<IntelligenceStreamEvent> Chunk(string data, IntelligenceStreamAssembler assembler, Dictionary<int, string> calls, ref string? finish, ref string model,
            ref bool isRefused)
        {
            var events = new List<IntelligenceStreamEvent>();
            using var document = JsonDocument.Parse(data);
            var root = document.RootElement;
            if (root.TryGetProperty("error", out var error))
            {
                events.Add(assembler.Failed(ErrorOf(error)));
                return events;
            }

            model = ConversationWireOpenAI.String(root, "model") ?? model;
            if (root.TryGetProperty("choices", out var choices) && choices.ValueKind == JsonValueKind.Array && choices.GetArrayLength() > 0)
            {
                var choice = choices[0];
                if (choice.TryGetProperty("delta", out var delta) && delta.ValueKind == JsonValueKind.Object)
                {
                    Add(events, assembler.Text(ConversationWireOpenAI.String(delta, "content")));

                    // A refusal streamed is a refusal, as in a whole answer: its words are not the answer's.
                    isRefused |= ConversationWireOpenAI.String(delta, "refusal") is { Length: > 0 };
                    if (delta.TryGetProperty("tool_calls", out var fragments) && fragments.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var fragment in fragments.EnumerateArray())
                            Fragment(events, assembler, calls, fragment);
                    }
                }

                finish = ConversationWireOpenAI.String(choice, "finish_reason") ?? finish;
            }

            if (root.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object)
                events.Add(assembler.Usage(ConversationWireOpenAI.UsageOf(root)));

            return events;
        }

        // A call is known by its index: its first fragment brings its id, most often its name too, the rest its arguments. A
        // name that comes later is taken; an id another call of the answer has is replaced, so two calls never merge.
        private static void Fragment(List<IntelligenceStreamEvent> events, IntelligenceStreamAssembler assembler, Dictionary<int, string> calls, JsonElement fragment)
        {
            var index = fragment.TryGetProperty("index", out var at) && at.TryGetInt32(out var number) ? number : calls.Count;
            var function = fragment.TryGetProperty("function", out var found) ? found : default;
            var name = ConversationWireOpenAI.String(function, "name");
            if (!calls.TryGetValue(index, out var id))
            {
                id = ConversationWireOpenAI.String(fragment, "id") is { Length: > 0 } given && !calls.ContainsValue(given) ? given : ConversationWireOpenAI.NewCallId();
                calls[index] = id;
                Add(events, assembler.CallStarted(id, name ?? string.Empty));
            }
            else if (name is { Length: > 0 })
            {
                assembler.CallNamed(id, name);
            }

            Add(events, assembler.Arguments(id, ConversationWireOpenAI.String(function, "arguments")));
        }

        // The calls end, those whole said so, and the answer is complete: refused when the model refused, whatever else it sent.
        private static List<IntelligenceStreamEvent> End(IntelligenceStreamAssembler assembler, string finish, string model, bool isRefused)
        {
            var events = new List<IntelligenceStreamEvent>(assembler.EndCalls());
            events.Add(assembler.Completed(isRefused ? IntelligenceConversationStopKind.Refused : ConversationWireOpenAI.StopOf(finish), model));
            return events;
        }

        // An error said inside a stream: its kind, from its type or code; its words are not read.
        private static IntelligenceTransportErrorCode ErrorOf(JsonElement error)
        {
            var kind = (ConversationWireOpenAI.String(error, "type") ?? string.Empty) + " " + (ConversationWireOpenAI.String(error, "code") ?? string.Empty);
            if (kind.Contains("rate_limit", StringComparison.Ordinal))
                return IntelligenceTransportErrorCode.Throttled;

            if (kind.Contains("server_error", StringComparison.Ordinal) || kind.Contains("overloaded", StringComparison.Ordinal))
                return IntelligenceTransportErrorCode.Unavailable;

            return IntelligenceTransportErrorCode.Rejected;
        }

        // An answer that cannot be read is a failure with no transport category.
        private static IntelligenceStreamEvent Unreadable(IntelligenceStreamAssembler assembler)
        {
            return assembler.Failed(null);
        }

        private static void Add(List<IntelligenceStreamEvent> events, IntelligenceStreamEvent? item)
        {
            if (item is not null)
                events.Add(item);
        }

        #endregion
    }
}
