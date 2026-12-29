using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using ModelContextProtocol.Protocol;
using OutWit.Shared.Intelligence.Tools.Model;

namespace OutWit.Shared.Intelligence.Mcp
{
    /// <summary>
    /// The application's tools and their answers in the protocol's words.
    /// </summary>
    internal static class IntelligenceMcpTools
    {
        #region Constants

        private const int LONGEST_NAME = 100;

        private const string TYPE = "type";

        private const string OBJECT = "object";

        #endregion

        #region Functions

        /// <summary>
        /// A tool as a client lists it, with what it may call on its own and what it had better ask its person about.
        /// </summary>
        /// <param name="tool">The tool.</param>
        /// <returns>The description.</returns>
        public static Tool Describe(IntelligenceToolDefinition tool)
        {
            return new Tool
            {
                Name = tool.Name,
                Title = string.IsNullOrWhiteSpace(tool.Title) ? null : tool.Title,
                Description = tool.Description,
                InputSchema = Input(tool.InputSchema),
                OutputSchema = Output(tool.OutputSchema),
                Annotations = Hints(tool)
            };
        }

        /// <summary>
        /// How a call ended, as a client reads it: the answer's parts in order, an object as structured content too; or an
        /// error in words. Some clients give their model the structured content alone when there is any, and an image beside it
        /// is lost: then it is left out, unless the tool declared its answer, which the protocol wants kept.
        /// </summary>
        /// <param name="tool">The tool.</param>
        /// <param name="result">The result.</param>
        /// <returns>The answer.</returns>
        public static CallToolResult Answer(IntelligenceToolDefinition tool, IntelligenceToolResult result)
        {
            if (!result.IsSucceeded)
                return new CallToolResult { IsError = true, Content = [new TextContentBlock { Text = result.Message.Length > 0 ? result.Message : result.Status.ToString() }] };

            var objects = result.Parts.OfType<IntelligenceToolJsonPart>().ToList();
            var isWhole = !result.Parts.OfType<IntelligenceToolImagePart>().Any() || Output(tool.OutputSchema) is not null;
            return new CallToolResult
            {
                Content = result.Parts.SelectMany(Blocks).ToList(),
                StructuredContent = isWhole && objects.Count == 1 && objects[0].Value.ValueKind == JsonValueKind.Object ? objects[0].Value : null
            };
        }

        /// <summary>
        /// The name a client gives itself, fit to be shown and logged: it is the client's word, and may be anything.
        /// </summary>
        /// <param name="client">What the client says of itself.</param>
        /// <returns>The name; null when it gives none.</returns>
        public static string? NameOf(Implementation? client)
        {
            var name = new string((client?.Name ?? string.Empty).Where(character => !char.IsControl(character)).Take(LONGEST_NAME).ToArray()).Trim();
            return name.Length > 0 ? name : null;
        }

        #endregion

        #region Tools

        private static ToolAnnotations Hints(IntelligenceToolDefinition tool)
        {
            if (tool.Effect == IntelligenceToolEffect.Read)
                return new ToolAnnotations { ReadOnlyHint = true, OpenWorldHint = false };

            // What is sent beyond the application is not taken back: as much to ask about as what is changed or removed.
            return new ToolAnnotations
            {
                ReadOnlyHint = false,
                DestructiveHint = tool.Effect is IntelligenceToolEffect.Modify or IntelligenceToolEffect.Delete or IntelligenceToolEffect.Publish,
                IdempotentHint = tool.Replay == IntelligenceToolReplay.Idempotent,
                // Unsaid means yes to a client, and it asks its person about every such call.
                OpenWorldHint = tool.Effect == IntelligenceToolEffect.Publish
            };
        }

        // The protocol takes no schema of arguments whose type is not said to be an object; a call's arguments always are one.
        private static JsonElement Input(string schema)
        {
            using var document = JsonDocument.Parse(schema);
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream))
            {
                writer.WriteStartObject();
                writer.WriteString(TYPE, OBJECT);
                foreach (var member in document.RootElement.EnumerateObject().Where(member => !member.NameEquals(TYPE)))
                    member.WriteTo(writer);

                writer.WriteEndObject();
            }

            using var written = JsonDocument.Parse(stream.ToArray());
            return written.RootElement.Clone();
        }

        // Clients of the protocol's earlier revisions take a declared answer that is an object, and no list with any other.
        private static JsonElement? Output(string? schema)
        {
            if (string.IsNullOrWhiteSpace(schema))
                return null;

            using var document = JsonDocument.Parse(schema);
            var root = document.RootElement;
            return root.TryGetProperty(TYPE, out var type) && type.ValueKind == JsonValueKind.String && type.ValueEquals(OBJECT) ? root.Clone() : null;
        }

        private static IEnumerable<ContentBlock> Blocks(IntelligenceToolPart part)
        {
            switch (part)
            {
                case IntelligenceToolJsonPart json:
                    yield return new TextContentBlock { Text = json.Value.GetRawText() };
                    break;

                case IntelligenceToolTextPart text:
                    yield return new TextContentBlock { Text = text.Text };
                    break;

                case IntelligenceToolImagePart image:
                    // The protocol's image has no words of its own, and not every client's model sees.
                    yield return new TextContentBlock { Text = image.Description };
                    yield return ImageContentBlock.FromBytes(image.Data, image.MediaType);
                    break;
            }
        }

        #endregion
    }
}
