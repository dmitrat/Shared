using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using OutWit.Shared.Intelligence.Providers.Model;
using OutWit.Shared.Intelligence.Tools;
using OutWit.Shared.Intelligence.Tools.Model;
using OutWit.Shared.Intelligence.Tools.Schema;

namespace OutWit.Shared.Intelligence.Agent
{
    /// <summary>
    /// The search among the tools a model is not told of at once, for a service that has none of its own: the tool the
    /// session offers for it, how the tools are ranked by a call's words, and what of a kept conversation was found before.
    /// It runs nothing of the application, so no policy is asked.
    /// </summary>
    internal static class IntelligenceAgentSearch
    {
        #region Constants

        private const string DESCRIPTION =
            "This application has {0} more tools than are listed here{1}. This one finds them by a few words and adds them to yours: you can call them right after.";

        private const string SCHEMA = """
            {"type":"object","properties":{
            "words":{"type":"string","description":"A few words of what the tool would do, in the language these descriptions are written in."}},
            "required":["words"],"additionalProperties":false}
            """;

        // A small model heeds the instructions more than what a tool says of itself.
        private const string OWN_RULE =
            $"Most of the application's tools are not listed. When none of yours does what the person asks, call {IntelligenceAgentRuntime.FIND_TOOLS} first: before you answer, and before you ask them for anything.";

        // The search of a service says nothing of the application: not what its tools are for, nor in which language they are described.
        private const string SERVICE_RULE =
            "Most of the application's tools are not listed{0}. When none of yours does what the person asks, search for one first: before you answer, and before you ask them for anything. "
            + "Search in the language the tools are named in, whichever the person speaks. Only when nothing found does it, search once more in other words before you say that there is none.";

        private const string FOUND = "tools";

        private const string OTHERS = "others";

        private const string GROUPS = "groups";

        // As many as Claude's own search gives: enough to choose from, and few enough for a small model. Tools that fit no
        // worse than the last of them come too, up to a number: which of equals the model needs, only the model can tell.
        private const int MOST = 5;

        private const int MOST_WITH_EQUALS = 10;

        // The rest is told by name alone.
        private const int MOST_OTHERS = 20;

        // Two words of one stem: "event" and "events".
        private const int LEAST_STEM = 4;

        private const double STEM = 0.7;

        // A tool that shares only a common word with the question is no answer to it.
        private const double LEAST_OF_BEST = 0.25;

        private const double IN_NAME = 3;

        private const double IN_TITLE = 2;

        private const double IN_DESCRIPTION = 1;

        private static readonly IntelligenceToolSchema CHECKED = new(SCHEMA);

        private static readonly JsonSerializerOptions PLAIN = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        #endregion

        #region Functions

        /// <summary>
        /// The tool as the model is offered it.
        /// </summary>
        /// <param name="tools">The tools it finds among when the session opens: their groups are named.</param>
        /// <returns>The tool.</returns>
        public static IntelligenceToolDeclaration Tool(IReadOnlyList<IntelligenceToolDefinition> tools)
        {
            return new IntelligenceToolDeclaration
            {
                Name = IntelligenceAgentRuntime.FIND_TOOLS, InputSchema = CHECKED.Json,
                Description = string.Format(CultureInfo.InvariantCulture, DESCRIPTION, tools.Count, For(tools))
            };
        }

        /// <summary>
        /// What the instructions say of the tools the model is not told of.
        /// </summary>
        /// <param name="tools">The tools there are to find when the session opens: their groups are named.</param>
        /// <param name="isService">Whether the service searches itself.</param>
        /// <returns>The rule.</returns>
        public static string Rule(IReadOnlyList<IntelligenceToolDefinition> tools, bool isService)
        {
            return isService ? string.Format(CultureInfo.InvariantCulture, SERVICE_RULE, For(tools)) : OWN_RULE;
        }

        /// <summary>
        /// Answers a call of the search.
        /// </summary>
        /// <param name="arguments">The call's arguments.</param>
        /// <param name="tools">The tools to find among.</param>
        /// <param name="found">Those found, the best first.</param>
        /// <returns>The answer: the names found and those of the others that fit, or the groups there are when none does.</returns>
        public static IntelligenceToolResult Find(JsonElement arguments, IReadOnlyList<IntelligenceToolDefinition> tools, out IReadOnlyList<IntelligenceToolDefinition> found)
        {
            found = [];
            if (CHECKED.WhyNot(arguments) is { } why)
                return IntelligenceToolResult.Ended(IntelligenceToolStatus.InvalidArguments, why, IntelligenceToolDispatcher.INVALID_ARGUMENTS);

            var ranked = Rank(arguments.GetProperty("words").GetString()!, tools);
            found = ranked.TakeWhile((item, index) => index < MOST || index < MOST_WITH_EQUALS && item.Score >= ranked[MOST - 1].Score).Select(item => item.Tool).ToArray();
            var told = new JsonObject { [FOUND] = Names(found.Select(tool => tool.Name)) };
            if (found.Count == 0)
                told[GROUPS] = Names(Groups(tools));
            if (ranked.Count > found.Count)
                told[OTHERS] = Names(ranked.Skip(found.Count).Take(MOST_OTHERS).Select(item => item.Tool.Name));

            told["note"] = found.Count > 0 ? "These are among your tools now." : "No tool here has these words. Try others, in the language of the tools' names.";
            return IntelligenceToolResult.Succeeded(JsonSerializer.SerializeToElement(told, PLAIN));
        }

        /// <summary>
        /// The tools a kept conversation had come by: those its searches found and those it called, in that order.
        /// </summary>
        /// <param name="history">The conversation.</param>
        /// <returns>Their names; some may be no tools of the application any more.</returns>
        public static IEnumerable<string> Before(IReadOnlyList<IntelligenceMessage> history)
        {
            var searches = new HashSet<string>(StringComparer.Ordinal);
            foreach (var message in history)
            {
                foreach (var call in message.ToolCalls)
                    if (string.Equals(call.Name, IntelligenceAgentRuntime.FIND_TOOLS, StringComparison.Ordinal))
                        searches.Add(call.CallId);
                    else
                        yield return call.Name;

                foreach (var name in message.Parts.OfType<IntelligenceToolResultPart>().Where(result => !result.IsError && searches.Contains(result.CallId)).SelectMany(Named))
                    yield return name;
            }
        }

        private static List<string> Named(IntelligenceToolResultPart result)
        {
            try
            {
                using var answer = JsonDocument.Parse(string.Concat(result.Content.OfType<IntelligenceTextPart>().Select(text => text.Text)));
                return answer.RootElement.ValueKind == JsonValueKind.Object && answer.RootElement.TryGetProperty(FOUND, out var names) && names.ValueKind == JsonValueKind.Array
                    ? names.EnumerateArray().Where(name => name.ValueKind == JsonValueKind.String).Select(name => name.GetString()!).ToList()
                    : [];
            }
            catch (JsonException)
            {
                return [];
            }
        }

        // The tools that have the words, the best first: a word few tools have says more than one most of them have, and one in
        // a tool's name more than one in its description. No list of common words is needed, in any language.
        private static List<(IntelligenceToolDefinition Tool, double Score)> Rank(string words, IReadOnlyList<IntelligenceToolDefinition> tools)
        {
            var asked = Split(words).Distinct(StringComparer.Ordinal).ToList();
            var indexed = tools.Select(tool => (Tool: tool, Words: Weighed(tool))).ToList();
            var scores = new double[indexed.Count];
            foreach (var word in asked)
            {
                var hits = indexed.Select(item => item.Words.Select(own => own.Weight * Likeness(word, own.Word)).DefaultIfEmpty(0).Max()).ToList();
                var count = hits.Count(hit => hit > 0);
                var rarity = Math.Log(1 + (indexed.Count - count + 0.5) / (count + 0.5));
                for (var index = 0; index < scores.Length; index++)
                    scores[index] += hits[index] * rarity;
            }

            var least = scores.DefaultIfEmpty(0).Max() * LEAST_OF_BEST;
            return indexed.Select((item, index) => (item.Tool, Score: scores[index])).Where(item => item.Score > 0 && item.Score >= least)
                .OrderByDescending(item => item.Score).ThenBy(item => item.Tool.Name, StringComparer.Ordinal).ToList();
        }

        private static List<(string Word, double Weight)> Weighed(IntelligenceToolDefinition tool)
        {
            return Split(tool.Name).Select(word => (word, IN_NAME))
                .Concat(Split(tool.Title).Concat(Split(tool.Group)).Select(word => (word, IN_TITLE)))
                .Concat(Split(tool.Description).Select(word => (word, IN_DESCRIPTION))).ToList();
        }

        private static double Likeness(string asked, string own)
        {
            if (string.Equals(asked, own, StringComparison.Ordinal))
                return 1;

            return Math.Min(asked.Length, own.Length) >= LEAST_STEM && (asked.StartsWith(own, StringComparison.Ordinal) || own.StartsWith(asked, StringComparison.Ordinal)) ? STEM : 0;
        }

        private static IEnumerable<string> Split(string text)
        {
            var from = -1;
            for (var at = 0; at <= text.Length; at++)
            {
                if (at < text.Length && char.IsLetterOrDigit(text[at]))
                {
                    from = from < 0 ? at : from;
                    continue;
                }

                if (from >= 0)
                    yield return text[from..at].ToLowerInvariant();

                from = -1;
            }
        }

        private static string For(IReadOnlyList<IntelligenceToolDefinition> tools)
        {
            var groups = Groups(tools);
            return groups.Count == 0 ? string.Empty : ", for: " + string.Join(", ", groups);
        }

        private static List<string> Groups(IReadOnlyList<IntelligenceToolDefinition> tools)
        {
            return tools.Select(tool => tool.Group.Trim()).Where(group => group.Length > 0).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        }

        private static JsonArray Names(IEnumerable<string> names)
        {
            return new JsonArray(names.Select(name => (JsonNode)name).ToArray());
        }

        #endregion
    }
}
