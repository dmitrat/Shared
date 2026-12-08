using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OutWit.Shared.Intelligence.Tools
{
    /// <summary>
    /// A tool's canonical schema as the gate of its calls. The schema says once what the tool takes, and a call that
    /// sends anything else is refused in words, before the tool runs, that say which argument and why: a value of
    /// another type, a number outside its bounds, a value not among those listed, a string or an array of the wrong
    /// length, an argument the tool does not take, one it requires and did not get, one given twice.
    /// <para>
    /// The subset of JSON Schema held: <c>type</c> (a name or a list), <c>properties</c>, <c>required</c>,
    /// <c>additionalProperties</c> (true, false or a schema), <c>enum</c>, <c>const</c>, <c>minimum</c>,
    /// <c>maximum</c>, <c>exclusiveMinimum</c>, <c>exclusiveMaximum</c>, <c>minLength</c>, <c>maxLength</c>,
    /// <c>pattern</c>, <c>items</c>, <c>minItems</c>, <c>maxItems</c>, at any depth; <c>description</c>,
    /// <c>title</c>, <c>default</c>, <c>examples</c> and <c>format</c> are read by no one. Any other keyword is refused
    /// when the schema is read. Two rules differ from JSON Schema's defaults, on purpose: an argument sent as
    /// <c>null</c> is an argument not sent, and a tool takes no argument its schema does not name unless
    /// <c>additionalProperties</c> says otherwise (an object member without <c>properties</c> is free-form).
    /// </para>
    /// </summary>
    public sealed class IntelligenceToolSchema
    {
        #region Constants

        /// <summary>
        /// The deepest a value may nest.
        /// </summary>
        public const int MAXIMUM_DEPTH = 32;

        /// <summary>
        /// The most characters a call's arguments may take, written as JSON.
        /// </summary>
        public const int MAXIMUM_LENGTH = 1_000_000;

        #endregion

        #region Fields

        private readonly IntelligenceToolSchemaNode m_root;

        #endregion

        #region Constructors

        /// <summary>
        /// Reads a schema.
        /// </summary>
        /// <param name="schemaJson">The schema, JSON; blank is a tool without arguments.</param>
        /// <exception cref="IntelligenceToolSchemaException">The schema is not JSON, or uses what is not held.</exception>
        public IntelligenceToolSchema(string? schemaJson)
        {
            Json = string.IsNullOrWhiteSpace(schemaJson) ? IntelligenceToolDefinition.NO_ARGUMENTS : schemaJson;

            try
            {
                using var document = JsonDocument.Parse(Json);
                m_root = IntelligenceToolSchemaReader.Read(document.RootElement, "");
            }
            catch (JsonException exception)
            {
                throw new IntelligenceToolSchemaException($"the schema is not JSON: {exception.Message}", exception);
            }
        }

        #endregion

        #region Functions

        /// <summary>
        /// Why a call's arguments are not what the tool takes.
        /// </summary>
        /// <param name="arguments">The arguments of the call; undefined or null is a call without arguments.</param>
        /// <returns>The first problem, in words; null when the tool takes them.</returns>
        public string? WhyNot(JsonElement arguments)
        {
            if (arguments.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
                return m_root.Required.FirstOrDefault() is { } required ? $"the argument '{required}' is required" : null;

            if (arguments.ValueKind != JsonValueKind.Object)
                return $"the arguments are {IntelligenceToolJson.Named(IntelligenceToolJson.KindOf(arguments))}; a tool takes an object of named arguments";

            if (arguments.GetRawText().Length > MAXIMUM_LENGTH)
                return $"the arguments are longer than {MAXIMUM_LENGTH:N0} characters";

            // However free-form a member is, the whole is bounded.
            if (DepthOf(arguments) > MAXIMUM_DEPTH)
                return $"the arguments nest deeper than {MAXIMUM_DEPTH} levels";

            return WhyNotObject(m_root, arguments, "", 1, true);
        }

        /// <summary>
        /// Why a tool's answer is not what its output schema declares.
        /// </summary>
        /// <param name="answer">The answer.</param>
        /// <returns>The first problem, in words; null when the answer is as declared.</returns>
        public string? WhyNotAnswer(JsonElement answer)
        {
            return WhyNotValue(m_root, answer, "", 1, false);
        }

        private static string? WhyNotObject(IntelligenceToolSchemaNode node, JsonElement value, string path, int depth, bool isArguments)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var member in value.EnumerateObject())
            {
                var at = Join(path, member.Name);
                if (!seen.Add(member.Name))
                    return $"{Subject(at, isArguments)} is given twice";

                // A member sent as null is a member not sent.
                if (member.Value.ValueKind == JsonValueKind.Null)
                    continue;

                var property = node.Properties.FirstOrDefault(candidate => string.Equals(candidate.Key, member.Name, StringComparison.Ordinal)).Value;
                if (property == null)
                {
                    if (WhyNotOther(node, member.Name, member.Value, path, depth, isArguments) is { } other)
                        return other;

                    continue;
                }

                if (WhyNotValue(property, member.Value, at, depth + 1, isArguments) is { } why)
                    return why;
            }

            foreach (var required in node.Required)
            {
                if (!value.TryGetProperty(required, out var given) || given.ValueKind == JsonValueKind.Null)
                    return $"{Subject(Join(path, required), isArguments)} is required";
            }

            return null;
        }

        private static string? WhyNotOther(IntelligenceToolSchemaNode node, string name, JsonElement value, string path, int depth, bool isArguments)
        {
            if (node.TakesOthers)
                return node.Others == null ? null : WhyNotValue(node.Others, value, Join(path, name), depth + 1, isArguments);

            var names = string.Join(", ", node.Properties.Select(candidate => candidate.Key));
            if (path.Length == 0 && isArguments)
            {
                return node.Properties.Count == 0
                    ? $"the tool takes no arguments, and '{name}' was sent"
                    : $"the tool takes no argument '{name}'; it takes: {names}";
            }

            // An object without named members is free-form.
            if (!node.HasProperties)
                return null;

            return node.Properties.Count == 0
                ? $"{Subject(path, isArguments)} has no members, and '{name}' was sent"
                : $"{Subject(path, isArguments)} has no member '{name}'; it has: {names}";
        }

        private static string? WhyNotValue(IntelligenceToolSchemaNode node, JsonElement value, string path, int depth, bool isArguments)
        {
            var subject = Subject(path, isArguments);
            if (depth > MAXIMUM_DEPTH)
                return $"{subject} nests deeper than {MAXIMUM_DEPTH} levels";

            if (node.Types.Count > 0 && !node.Types.Any(type => IntelligenceToolJson.Is(value, type)))
                return $"{subject} is {IntelligenceToolJson.Named(IntelligenceToolJson.KindOf(value))}; it takes {string.Join(" or ", node.Types.Where(type => type != IntelligenceToolJson.NULL).Select(IntelligenceToolJson.Named))}";

            if (node.Const is { } only && !IntelligenceToolJson.AreEqual(value, only))
                return $"{subject} is {IntelligenceToolJson.Show(value)}; it takes only {IntelligenceToolJson.Show(only)}";

            if (node.Enum is { } listed && !listed.Any(candidate => IntelligenceToolJson.AreEqual(value, candidate)))
                return $"{subject} is {IntelligenceToolJson.Show(value)}; it takes one of: {string.Join(", ", listed.Select(IntelligenceToolJson.Show))}";

            return value.ValueKind switch
            {
                JsonValueKind.Number => WhyNotNumber(node, value, subject),
                JsonValueKind.String => WhyNotString(node, value.GetString() ?? "", value, subject),
                JsonValueKind.Array => WhyNotArray(node, value, path, depth, isArguments),
                JsonValueKind.Object => WhyNotObject(node, value, path, depth, isArguments),
                _ => null
            };
        }

        private static string? WhyNotNumber(IntelligenceToolSchemaNode node, JsonElement value, string subject)
        {
            if (!value.TryGetDecimal(out var number))
                return null;

            var text = IntelligenceToolJson.Text(number);
            if (node.Minimum is { } minimum && number < minimum)
                return $"{subject} is {text}; the least it takes is {IntelligenceToolJson.Text(minimum)}";

            if (node.Maximum is { } maximum && number > maximum)
                return $"{subject} is {text}; the most it takes is {IntelligenceToolJson.Text(maximum)}";

            if (node.ExclusiveMinimum is { } above && number <= above)
                return $"{subject} is {text}; it takes more than {IntelligenceToolJson.Text(above)}";

            if (node.ExclusiveMaximum is { } below && number >= below)
                return $"{subject} is {text}; it takes less than {IntelligenceToolJson.Text(below)}";

            return null;
        }

        private static string? WhyNotString(IntelligenceToolSchemaNode node, string text, JsonElement value, string subject)
        {
            var length = text.Length;
            if (node.MinLength is { } fewest && length < fewest)
                return $"{subject} has {Counted(length, "character")}; it takes at least {fewest}";

            if (node.MaxLength is { } most && length > most)
                return $"{subject} has {Counted(length, "character")}; it takes at most {most}";

            if (node.Pattern is not { } pattern)
                return null;

            try
            {
                return pattern.IsMatch(text) ? null : $"{subject} is {IntelligenceToolJson.Show(value)}; it does not match the pattern {pattern}";
            }
            catch (RegexMatchTimeoutException)
            {
                return $"{subject} took too long to hold to the pattern {pattern}";
            }
        }

        private static string? WhyNotArray(IntelligenceToolSchemaNode node, JsonElement value, string path, int depth, bool isArguments)
        {
            var subject = Subject(path, isArguments);
            var count = value.GetArrayLength();
            if (node.MinItems is { } fewest && count < fewest)
                return $"{subject} has {Counted(count, "item")}; it takes at least {fewest}";

            if (node.MaxItems is { } most && count > most)
                return $"{subject} has {Counted(count, "item")}; it takes at most {most}";

            if (node.Items == null)
                return null;

            var index = 0;
            foreach (var item in value.EnumerateArray())
            {
                if (WhyNotValue(node.Items, item, $"{path}[{index}]", depth + 1, isArguments) is { } why)
                    return why;

                index++;
            }

            return null;
        }

        private static int DepthOf(JsonElement value)
        {
            var deepest = 0;
            var pending = new Stack<(JsonElement Value, int Depth)>();
            pending.Push((value, 1));
            while (pending.Count > 0)
            {
                var (current, depth) = pending.Pop();
                deepest = Math.Max(deepest, depth);
                if (deepest > MAXIMUM_DEPTH)
                    return deepest;

                if (current.ValueKind == JsonValueKind.Object)
                {
                    foreach (var member in current.EnumerateObject())
                        pending.Push((member.Value, depth + 1));
                }
                else if (current.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in current.EnumerateArray())
                        pending.Push((item, depth + 1));
                }
            }

            return deepest;
        }

        private static string Join(string path, string name)
        {
            return path.Length == 0 ? name : $"{path}.{name}";
        }

        private static string Subject(string path, bool isArguments)
        {
            if (isArguments)
                return $"the argument '{path}'";

            return path.Length == 0 ? "the answer" : $"the answer's '{path}'";
        }

        private static string Counted(int count, string noun)
        {
            return count == 1 ? $"1 {noun}" : $"{count} {noun}s";
        }

        #endregion

        #region Properties

        /// <summary>
        /// The schema as it was given.
        /// </summary>
        public string Json { get; }

        #endregion
    }
}
