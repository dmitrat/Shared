using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using OutWit.Shared.Intelligence.Providers.Interfaces;
using OutWit.Shared.Intelligence.Providers.Model;

namespace OutWit.Shared.Intelligence.Providers.Utils
{
    /// <summary>
    /// The messages of a conversation as JSON a host keeps: one text for a whole history or one for each turn, read one
    /// after another. What is written comes back equal, a provider's continuation character for character. The text says
    /// the version of its format. A later version adds: a part this one does not know is read as
    /// <see cref="IntelligenceUnreadPart"/> and written back as it was, and a member it does not know is passed over; a
    /// change an older version must not read past raises the number, and is refused here by name.
    /// </summary>
    public static class IntelligenceMessageJson
    {
        #region Constants

        /// <summary>
        /// The version of the format written.
        /// </summary>
        public const int FORMAT = 1;

        private const string FORMAT_NAME = "format";

        private const string MESSAGES = "messages";

        private const string ID = "id";

        private const string ROLE = "role";

        private const string PARTS = "parts";

        private const string CONTINUATION = "continuation";

        private const string CONTINUATION_PROVIDER = "continuationProvider";

        private const string IS_WITHDRAWN = "isWithdrawn";

        private const string IS_FROM_HOST = "isFromHost";

        private const string TYPE = "type";

        private const string TEXT = "text";

        private const string IS_CONTEXT = "isContext";

        private const string CONTEXT_MARK = "contextMark";

        private const string IMAGE = "image";

        private const string MEDIA_TYPE = "mediaType";

        private const string DESCRIPTION = "description";

        private const string DATA = "data";

        private const string KEY = "key";

        private const string TOOL_CALL = "toolCall";

        private const string TOOL_RESULT = "toolResult";

        private const string CALL_ID = "callId";

        private const string NAME = "name";

        private const string ARGUMENTS = "arguments";

        private const string CONTENT = "content";

        private const string IS_ERROR = "isError";

        private const string SUMMARY_TO = "summaryTo";

        #endregion

        #region Functions

        /// <summary>
        /// Messages as JSON.
        /// </summary>
        /// <param name="messages">The messages: a whole history, or those a turn added.</param>
        /// <param name="attachments">Where images are kept; null writes their bytes into the text.</param>
        /// <returns>The text.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="messages"/> is null.</exception>
        /// <exception cref="ArgumentException">A message holds a part of a type that is not this library's.</exception>
        public static string Write(IReadOnlyList<IntelligenceMessage> messages, IIntelligenceAttachments? attachments = null)
        {
            if (messages is null)
                throw new ArgumentNullException(nameof(messages));

            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream))
            {
                writer.WriteStartObject();
                writer.WriteNumber(FORMAT_NAME, FORMAT);
                writer.WriteStartArray(MESSAGES);
                foreach (var message in messages)
                    Write(writer, message, attachments);

                writer.WriteEndArray();
                writer.WriteEndObject();
            }

            return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
        }

        /// <summary>
        /// The messages of a text <see cref="Write(IReadOnlyList{IntelligenceMessage}, IIntelligenceAttachments)"/> made.
        /// </summary>
        /// <param name="json">The text.</param>
        /// <param name="attachments">Where images were kept; an image kept there is unread without it.</param>
        /// <returns>The messages, in order.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="json"/> is null.</exception>
        /// <exception cref="FormatException">The text is not kept messages, or is of a later format this version cannot read.</exception>
        public static IReadOnlyList<IntelligenceMessage> Read(string json, IIntelligenceAttachments? attachments = null)
        {
            if (json is null)
                throw new ArgumentNullException(nameof(json));

            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(json);
            }
            catch (JsonException exception)
            {
                throw new FormatException("The text is not the messages of a conversation: it is not JSON.", exception);
            }

            using (document)
            {
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty(FORMAT_NAME, out var format) || format.ValueKind != JsonValueKind.Number ||
                    !format.TryGetInt32(out var version) || version < 1)
                    throw new FormatException("The text is not the messages of a conversation: it does not say the version of its format.");

                if (version > FORMAT)
                    throw new FormatException(string.Format(CultureInfo.InvariantCulture,
                        "The messages were written in format {0} by a later version; this one reads up to {1}.", version, FORMAT));

                if (!root.TryGetProperty(MESSAGES, out var messages) || messages.ValueKind != JsonValueKind.Array)
                    throw new FormatException("The text is not the messages of a conversation: it holds no messages.");

                return messages.EnumerateArray().Select((message, index) => Message(message, index + 1, attachments)).ToList();
            }
        }

        private static void Write(Utf8JsonWriter writer, IntelligenceMessage message, IIntelligenceAttachments? attachments)
        {
            writer.WriteStartObject();
            writer.WriteString(ID, message.Id);
            writer.WriteString(ROLE, message.Role switch
            {
                IntelligenceRole.User => "user",
                IntelligenceRole.Assistant => "assistant",
                IntelligenceRole.Tool => "tool",
                _ => throw new ArgumentException($"a message has a role that is none: {message.Role}")
            });
            Write(writer, PARTS, message.Parts, attachments);
            if (message.Continuation is not null)
                writer.WriteString(CONTINUATION, message.Continuation);
            if (message.ContinuationProvider is not null)
                writer.WriteString(CONTINUATION_PROVIDER, message.ContinuationProvider);
            if (message.IsWithdrawn)
                writer.WriteBoolean(IS_WITHDRAWN, true);
            if (message.IsFromHost)
                writer.WriteBoolean(IS_FROM_HOST, true);
            if (message.SummaryTo is not null)
                writer.WriteString(SUMMARY_TO, message.SummaryTo);

            writer.WriteEndObject();
        }

        private static void Write(Utf8JsonWriter writer, string name, IReadOnlyList<IntelligencePart> parts, IIntelligenceAttachments? attachments)
        {
            writer.WriteStartArray(name);
            foreach (var part in parts)
                Write(writer, part, attachments);

            writer.WriteEndArray();
        }

        private static void Write(Utf8JsonWriter writer, IntelligencePart part, IIntelligenceAttachments? attachments)
        {
            if (part is IntelligenceUnreadPart unread)
            {
                writer.WriteRawValue(unread.Json);
                return;
            }

            writer.WriteStartObject();
            switch (part)
            {
                case IntelligenceTextPart text:
                    writer.WriteString(TYPE, TEXT);
                    writer.WriteString(TEXT, text.Text);
                    if (text.IsContext)
                        writer.WriteBoolean(IS_CONTEXT, true);
                    if (text.ContextMark is not null)
                        writer.WriteString(CONTEXT_MARK, text.ContextMark);
                    break;

                case IntelligenceImagePart image:
                    writer.WriteString(TYPE, IMAGE);
                    writer.WriteString(MEDIA_TYPE, image.MediaType);
                    if (attachments is null)
                        writer.WriteBase64String(DATA, image.Data);
                    else
                        writer.WriteString(KEY, attachments.Keep(image.MediaType, image.Data));
                    if (image.Description is not null)
                        writer.WriteString(DESCRIPTION, image.Description);
                    break;

                case IntelligenceToolCallPart call:
                    writer.WriteString(TYPE, TOOL_CALL);
                    writer.WriteString(CALL_ID, call.CallId);
                    writer.WriteString(NAME, call.Name);
                    writer.WriteString(ARGUMENTS, call.Arguments);
                    break;

                case IntelligenceToolResultPart result:
                    writer.WriteString(TYPE, TOOL_RESULT);
                    writer.WriteString(CALL_ID, result.CallId);
                    if (result.IsError)
                        writer.WriteBoolean(IS_ERROR, true);
                    Write(writer, CONTENT, result.Content, attachments);
                    break;

                default:
                    throw new ArgumentException($"a message holds a part of a type that cannot be kept: {part.GetType().Name}");
            }

            writer.WriteEndObject();
        }

        private static IntelligenceMessage Message(JsonElement message, int number, IIntelligenceAttachments? attachments)
        {
            if (message.ValueKind != JsonValueKind.Object || !message.TryGetProperty(PARTS, out var parts) || parts.ValueKind != JsonValueKind.Array)
                throw new FormatException($"Message {number} is not a message: it has no parts.");

            var role = String(message, ROLE) switch
            {
                "user" => IntelligenceRole.User,
                "assistant" => IntelligenceRole.Assistant,
                "tool" => IntelligenceRole.Tool,
                _ => throw new FormatException($"Message {number} does not say who speaks, or says one this version does not know.")
            };
            var read = new IntelligenceMessage
            {
                Role = role, Parts = Parts(parts, attachments), Continuation = String(message, CONTINUATION), ContinuationProvider = String(message, CONTINUATION_PROVIDER),
                IsWithdrawn = Boolean(message, IS_WITHDRAWN), IsFromHost = Boolean(message, IS_FROM_HOST),
                SummaryTo = String(message, SUMMARY_TO)
            };
            if (String(message, ID) is { Length: > 0 } id)
                read.Id = id;

            return read;
        }

        private static List<IntelligencePart> Parts(JsonElement parts, IIntelligenceAttachments? attachments)
        {
            return parts.EnumerateArray().Select(part => Part(part, attachments) ?? new IntelligenceUnreadPart(String(part, TYPE) ?? string.Empty, part.GetRawText())).ToList();
        }

        // A part this version knows and finds whole; null for any other.
        private static IntelligencePart? Part(JsonElement part, IIntelligenceAttachments? attachments)
        {
            switch (String(part, TYPE))
            {
                case TEXT when String(part, TEXT) is { } text:
                    return new IntelligenceTextPart(text) { IsContext = Boolean(part, IS_CONTEXT), ContextMark = String(part, CONTEXT_MARK) };

                case IMAGE when String(part, MEDIA_TYPE) is { } mediaType:
                    if (part.TryGetProperty(DATA, out var data) && data.ValueKind == JsonValueKind.String && data.TryGetBytesFromBase64(out var bytes))
                        return new IntelligenceImagePart(mediaType, bytes) { Description = String(part, DESCRIPTION) };

                    return String(part, KEY) is { } key && attachments?.Find(key) is { } kept
                        ? new IntelligenceImagePart(mediaType, kept) { Description = String(part, DESCRIPTION) }
                        : null;

                case TOOL_CALL when String(part, CALL_ID) is { } callId && String(part, NAME) is { } name && String(part, ARGUMENTS) is { } arguments:
                    return new IntelligenceToolCallPart(callId, name, arguments);

                case TOOL_RESULT when String(part, CALL_ID) is { } answered && part.TryGetProperty(CONTENT, out var content) && content.ValueKind == JsonValueKind.Array:
                    return new IntelligenceToolResultPart(answered, Parts(content, attachments), Boolean(part, IS_ERROR));

                default:
                    return null;
            }
        }

        private static string? String(JsonElement element, string name)
        {
            return element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        }

        private static bool Boolean(JsonElement element, string name)
        {
            return element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;
        }

        #endregion
    }
}
