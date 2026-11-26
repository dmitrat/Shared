using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace OutWit.Shared.Intelligence.Provider.Anthropic
{
    /// <summary>
    /// Cuts an answer's schema to what Claude's structured outputs take, as Anthropic's Python and TypeScript SDKs do
    /// before they send one (the C# SDK sends a schema as it is given, and the API refuses it with HTTP 400): every
    /// object is closed (<c>additionalProperties: false</c>), <c>oneOf</c> is read as <c>anyOf</c>, and the constraints
    /// Claude does not take (an array's counts but a minimum of 0 or 1, its items by place, a number's bounds, a
    /// string's length and pattern, a format it does not know, <c>not</c>) leave the schema and are said in its
    /// description instead, so the model still reads them. A caller checks the answer against its own schema.
    /// </summary>
    internal static class SchemaPolicyAnthropic
    {
        #region Constants

        private const string ADDITIONAL_PROPERTIES = "additionalProperties";

        private const string DESCRIPTION = "description";

        private const string MIN_ITEMS = "minItems";

        private const string FORMAT = "format";

        private const string ONE_OF = "oneOf";

        private const string ANY_OF = "anyOf";

        // Constraints Claude's structured outputs refuse: said in the description, left out of the schema.
        private static readonly string[] SAID =
        [
            "maxItems", "prefixItems", "uniqueItems", "contains", "minContains", "maxContains",
            "minimum", "maximum", "exclusiveMinimum", "exclusiveMaximum", "multipleOf",
            "minLength", "maxLength", "pattern", "minProperties", "maxProperties", "not"
        ];

        // The string formats Claude's structured outputs take.
        private static readonly HashSet<string> FORMATS = new(StringComparer.Ordinal)
        {
            "date-time", "time", "date", "duration", "email", "hostname", "uri", "ipv4", "ipv6", "uuid"
        };

        // Where a schema holds other schemas: one, or an array of them.
        private static readonly string[] NESTED = ["items", ANY_OF, "allOf"];

        // Where a schema holds named schemas.
        private static readonly string[] DEFINITIONS = ["properties", "$defs", "definitions"];

        // A constraint said in words as written: a pattern's + stays a +, not +.
        private static readonly JsonSerializerOptions WORDS = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        #endregion

        #region Functions

        /// <summary>
        /// The schema as Claude takes it.
        /// </summary>
        /// <param name="schema">The caller's schema.</param>
        /// <returns>A copy: each object closed, what Claude refuses said in descriptions; the caller's schema unchanged.</returns>
        internal static JsonObject Cut(JsonObject schema)
        {
            var copy = (JsonObject)schema.DeepClone();
            Visit(copy);
            return copy;
        }

        #endregion

        #region Tools

        private static void Visit(JsonNode? node)
        {
            if (node is JsonArray array)
            {
                foreach (var item in array)
                    Visit(item);
                return;
            }

            if (node is not JsonObject schema)
                return;

            var said = new List<string>();
            foreach (var key in SAID)
                Say(schema, key, said);

            if (schema[MIN_ITEMS] is JsonValue least && least.TryGetValue<int>(out var count) && count > 1)
                Say(schema, MIN_ITEMS, said);

            if (schema[FORMAT] is JsonValue format && (!format.TryGetValue<string>(out var name) || !FORMATS.Contains(name)))
                Say(schema, FORMAT, said);

            if (schema[ONE_OF] is JsonArray choices && !schema.ContainsKey(ANY_OF))
            {
                schema.Remove(ONE_OF);
                schema[ANY_OF] = choices;
            }

            if (said.Count > 0)
            {
                var described = schema[DESCRIPTION] is JsonValue text && text.TryGetValue<string>(out var words) && words.Length > 0 ? words + "\n\n" : "";
                schema[DESCRIPTION] = described + "{" + string.Join(", ", said) + "}";
            }

            if (schema.ContainsKey("properties") || IsObjectType(schema))
                schema[ADDITIONAL_PROPERTIES] = false;

            foreach (var key in NESTED)
                Visit(schema[key]);

            foreach (var key in DEFINITIONS)
            {
                if (schema[key] is JsonObject named)
                {
                    foreach (var pair in named.ToList())
                        Visit(pair.Value);
                }
            }
        }

        private static void Say(JsonObject schema, string key, List<string> said)
        {
            if (!schema.TryGetPropertyValue(key, out var value))
                return;

            said.Add($"{key}: {value?.ToJsonString(WORDS) ?? "null"}");
            schema.Remove(key);
        }

        private static bool IsObjectType(JsonObject schema)
        {
            return schema["type"] switch
            {
                JsonValue value => value.TryGetValue<string>(out var type) && type == "object",
                JsonArray types => types.Any(item => item is JsonValue value && value.TryGetValue<string>(out var type) && type == "object"),
                _ => false
            };
        }

        #endregion
    }
}
