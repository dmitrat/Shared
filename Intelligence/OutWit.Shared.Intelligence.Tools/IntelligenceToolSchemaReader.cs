using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OutWit.Shared.Intelligence.Tools
{
    /// <summary>
    /// Reads a tool's schema into the nodes the validator holds values to. Only the documented subset of JSON Schema
    /// is read, and all of it is enforced: a keyword outside it is refused here, when the tool is defined, so that a
    /// schema never promises a check the validator would not make.
    /// </summary>
    internal static class IntelligenceToolSchemaReader
    {
        #region Constants

        /// <summary>The keywords the validator enforces.</summary>
        public static readonly IReadOnlyList<string> ENFORCED =
        [
            "type", "properties", "required", "additionalProperties", "enum", "const",
            "minimum", "maximum", "exclusiveMinimum", "exclusiveMaximum",
            "minLength", "maxLength", "pattern", "items", "minItems", "maxItems"
        ];

        /// <summary>The keywords that only describe and are read by no one here.</summary>
        public static readonly IReadOnlyList<string> ANNOTATIONS = ["description", "title", "default", "examples", "format", "$schema", "$comment"];

        private static readonly TimeSpan PATTERN_TIMEOUT = TimeSpan.FromMilliseconds(100);

        #endregion

        #region Functions

        /// <summary>
        /// Reads a schema.
        /// </summary>
        /// <param name="schema">The schema, an object.</param>
        /// <param name="where">Where it stands in the whole schema, for the refusal.</param>
        /// <returns>The node.</returns>
        /// <exception cref="IntelligenceToolSchemaException">The schema uses what is not held, or says it wrongly.</exception>
        public static IntelligenceToolSchemaNode Read(JsonElement schema, string where)
        {
            if (schema.ValueKind != JsonValueKind.Object)
                throw Refuse(where, "is not a schema object");

            var node = new IntelligenceToolSchemaNode();
            foreach (var keyword in schema.EnumerateObject())
            {
                if (ANNOTATIONS.Contains(keyword.Name))
                    continue;

                if (!ENFORCED.Contains(keyword.Name))
                    throw Refuse(where, $"uses '{keyword.Name}', which is not checked here; the schema may use: {string.Join(", ", ENFORCED)}");

                ReadKeyword(node, keyword, where);
            }

            return node;
        }

        private static void ReadKeyword(IntelligenceToolSchemaNode node, JsonProperty keyword, string where)
        {
            var value = keyword.Value;
            switch (keyword.Name)
            {
                case "type":
                    ReadTypes(node, value, where);
                    break;

                case "properties":
                    if (value.ValueKind != JsonValueKind.Object)
                        throw Refuse(where, "has 'properties' that are not an object");

                    node.HasProperties = true;
                    foreach (var property in value.EnumerateObject())
                        node.Properties.Add(new KeyValuePair<string, IntelligenceToolSchemaNode>(property.Name, Read(property.Value, Join(where, property.Name))));
                    break;

                case "required":
                    if (value.ValueKind != JsonValueKind.Array || value.EnumerateArray().Any(item => item.ValueKind != JsonValueKind.String))
                        throw Refuse(where, "has 'required' that is not an array of names");

                    node.Required.AddRange(value.EnumerateArray().Select(item => item.GetString()!));
                    break;

                case "additionalProperties":
                    if (value.ValueKind == JsonValueKind.Object)
                    {
                        node.TakesOthers = true;
                        node.Others = Read(value, Join(where, "additionalProperties"));
                    }
                    else if (value.ValueKind is JsonValueKind.True or JsonValueKind.False)
                        node.TakesOthers = value.ValueKind == JsonValueKind.True;
                    else
                        throw Refuse(where, "has 'additionalProperties' that is neither true, false nor a schema");
                    break;

                case "enum":
                    if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() == 0)
                        throw Refuse(where, "has an 'enum' that is not a list of values");

                    node.Enum = value.EnumerateArray().Select(item => item.Clone()).ToList();
                    break;

                case "const":
                    node.Const = value.Clone();
                    break;

                case "minimum":
                    node.Minimum = Number(value, keyword.Name, where);
                    break;

                case "maximum":
                    node.Maximum = Number(value, keyword.Name, where);
                    break;

                case "exclusiveMinimum":
                    node.ExclusiveMinimum = Number(value, keyword.Name, where);
                    break;

                case "exclusiveMaximum":
                    node.ExclusiveMaximum = Number(value, keyword.Name, where);
                    break;

                case "minLength":
                    node.MinLength = Count(value, keyword.Name, where);
                    break;

                case "maxLength":
                    node.MaxLength = Count(value, keyword.Name, where);
                    break;

                case "pattern":
                    node.Pattern = Pattern(value, where);
                    break;

                case "items":
                    node.Items = Read(value, Join(where, "items"));
                    break;

                case "minItems":
                    node.MinItems = Count(value, keyword.Name, where);
                    break;

                case "maxItems":
                    node.MaxItems = Count(value, keyword.Name, where);
                    break;
            }
        }

        private static void ReadTypes(IntelligenceToolSchemaNode node, JsonElement value, string where)
        {
            var types = value.ValueKind switch
            {
                JsonValueKind.String => [value.GetString()!],
                JsonValueKind.Array when value.EnumerateArray().All(item => item.ValueKind == JsonValueKind.String) => value.EnumerateArray().Select(item => item.GetString()!).ToList(),
                _ => throw Refuse(where, "has a 'type' that is neither a name nor a list of names")
            };

            if (types.FirstOrDefault(type => !IntelligenceToolJson.IsType(type)) is { } unknown)
                throw Refuse(where, $"names the type '{unknown}', which JSON Schema does not have");

            node.Types.AddRange(types);
        }

        private static decimal Number(JsonElement value, string keyword, string where)
        {
            if (value.ValueKind != JsonValueKind.Number || !value.TryGetDecimal(out var number))
                throw Refuse(where, $"has a '{keyword}' that is not a number");

            return number;
        }

        private static int Count(JsonElement value, string keyword, string where)
        {
            if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var count) || count < 0)
                throw Refuse(where, $"has a '{keyword}' that is not a count");

            return count;
        }

        private static Regex Pattern(JsonElement value, string where)
        {
            if (value.ValueKind != JsonValueKind.String)
                throw Refuse(where, "has a 'pattern' that is not text");

            try
            {
                return new Regex(value.GetString()!, RegexOptions.CultureInvariant, PATTERN_TIMEOUT);
            }
            catch (ArgumentException exception)
            {
                throw new IntelligenceToolSchemaException($"{Subject(where)} has a 'pattern' that is no regular expression: {exception.Message}", exception);
            }
        }

        private static string Join(string where, string name)
        {
            return where.Length == 0 ? name : $"{where}.{name}";
        }

        private static IntelligenceToolSchemaException Refuse(string where, string what)
        {
            return new IntelligenceToolSchemaException($"{Subject(where)} {what}");
        }

        private static string Subject(string where)
        {
            return where.Length == 0 ? "the schema" : $"the schema of '{where}'";
        }

        #endregion
    }
}
