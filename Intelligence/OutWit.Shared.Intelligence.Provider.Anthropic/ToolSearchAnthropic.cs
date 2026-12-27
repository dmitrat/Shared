using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using OutWit.Shared.Intelligence.Providers.Model;

namespace OutWit.Shared.Intelligence.Provider.Anthropic
{
    /// <summary>
    /// Claude's own search among the tools it is not told of at once: the tools of a request with those marked, and what
    /// Claude searched and found before, kept among a message's continuation, made fit for the request it goes back in.
    /// </summary>
    internal static class ToolSearchAnthropic
    {
        #region Constants

        /// <summary>
        /// The block of a search Claude made: its words.
        /// </summary>
        public const string USE = "server_tool_use";

        /// <summary>
        /// The block of what a search found: the tools' names.
        /// </summary>
        public const string RESULT = "tool_search_tool_result";

        private const string TOOL_TYPE = "tool_search_tool_bm25_20251119";

        private const string TOOL_NAME = "tool_search_tool_bm25";

        private const string REFERENCES = "tool_references";

        // Where one word of a tool's name ends and the next begins: "report_rename", "report-rename", "reportRename".
        private static readonly Regex WORDS = new("[_\\-]+|(?<=[a-z0-9])(?=[A-Z])", RegexOptions.CultureInvariant);

        #endregion

        #region Functions

        /// <summary>
        /// Whether a request's tools are searched by Claude: some are deferred, and the model searches.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <param name="model">The model it goes to.</param>
        /// <returns>True when they are; a model that does not search is told of every tool at once.</returns>
        public static bool IsUsed(IntelligenceConversationRequest request, string model)
        {
            return request.Tools.Any(tool => tool.IsDeferred) && ThinkingPolicyAnthropic.TakesToolSearch(model);
        }

        /// <summary>
        /// The tools of a request: those told at once, the search, those it finds.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <param name="model">The model it goes to.</param>
        /// <param name="last">The last tool a mark of the cache may stand on: none is allowed on a deferred one.</param>
        /// <returns>The tools as the API has them.</returns>
        public static List<JsonObject> Tools(IntelligenceConversationRequest request, string model, out JsonObject? last)
        {
            var isUsed = IsUsed(request, model);
            var tools = request.Tools.Where(tool => !isUsed || !tool.IsDeferred).Select(Tool).ToList();
            if (isUsed)
                tools.Add(new JsonObject { ["type"] = TOOL_TYPE, ["name"] = TOOL_NAME });

            last = tools.LastOrDefault();
            foreach (var tool in isUsed ? request.Tools.Where(tool => tool.IsDeferred) : [])
            {
                var deferred = Tool(tool);
                deferred["description"] = Findable(tool);
                deferred["defer_loading"] = true;
                tools.Add(deferred);
            }

            return tools;
        }

        /// <summary>
        /// Makes the searches of a conversation fit for a request: none goes to a request that does not search; a search goes
        /// back only with what it found, unless that is still to come; and a tool that is no longer here is no longer found,
        /// or the service would refuse every request from then on.
        /// </summary>
        /// <param name="turns">The conversation's turns, as the API has them.</param>
        /// <param name="request">The request.</param>
        /// <param name="model">The model it goes to.</param>
        public static void Settle(IReadOnlyList<JsonObject> turns, IntelligenceConversationRequest request, string model)
        {
            var said = turns.Where(turn => Text(turn, "role") == "assistant").Select(turn => turn["content"]).OfType<JsonArray>().ToList();
            var blocks = said.SelectMany(content => content.OfType<JsonObject>().Where(block => IsSearch(Text(block, "type"))).Select(block => (Content: content, Block: block))).ToList();
            if (blocks.Count == 0)
                return;

            var isUsed = IsUsed(request, model);
            // The search names itself among what it found when nothing else fits, and that goes back like the rest.
            var names = request.Tools.Select(tool => tool.Name).Append(TOOL_NAME).ToHashSet(StringComparer.Ordinal);
            var asked = blocks.Where(item => Text(item.Block, "type") == USE).Select(item => Text(item.Block, "id")).ToHashSet();
            var found = blocks.Where(item => Text(item.Block, "type") == RESULT).Select(item => Text(item.Block, "tool_use_id")).ToHashSet();
            foreach (var (content, block) in blocks)
            {
                // Beside calls of the application's tools a search is answered only after them: in the model's next message.
                var isKept = isUsed && (Text(block, "type") == RESULT
                    ? asked.Contains(Text(block, "tool_use_id"))
                    : found.Contains(Text(block, "id")) || content == said[^1] && content.OfType<JsonObject>().Any(other => Text(other, "type") == "tool_use"));
                if (!isKept)
                    content.Remove(block);
                else if (block["content"] is JsonObject answer && answer[REFERENCES] is JsonArray references)
                    foreach (var reference in references.OfType<JsonObject>().Where(reference => !names.Contains(Text(reference, "tool_name") ?? string.Empty)).ToList())
                        references.Remove(reference);
            }
        }

        /// <summary>
        /// Whether a block is of a search: the search itself, or what it found.
        /// </summary>
        /// <param name="type">The block's type.</param>
        /// <returns>True when it is.</returns>
        public static bool IsSearch(string? type)
        {
            return type is USE or RESULT;
        }

        private static JsonObject Tool(IntelligenceToolDeclaration tool)
        {
            return new JsonObject { ["name"] = tool.Name, ["description"] = tool.Description, ["input_schema"] = JsonNode.Parse(tool.InputSchema) };
        }

        // Claude's search takes a tool's name for one word, so "rename" does not find report_rename: its words stand after what
        // the tool does.
        private static string Findable(IntelligenceToolDeclaration tool)
        {
            var words = WORDS.Split(tool.Name).Where(word => word.Length > 0).ToArray();
            return words.Length < 2 ? tool.Description : $"{tool.Description} ({string.Join(" ", words).ToLowerInvariant()})".TrimStart();
        }

        private static string? Text(JsonObject block, string name)
        {
            return block[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
        }

        #endregion
    }
}
