using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using OutWit.Common.Abstract;
using OutWit.Shared.Intelligence.Tools.Exceptions;
using OutWit.Shared.Intelligence.Tools.Model;

namespace OutWit.Shared.Intelligence.Tools.Schema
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
    /// <c>title</c>, <c>default</c>, <c>examples</c>, <c>format</c>, <c>$schema</c> and <c>$comment</c> are read by
    /// no one. Any other keyword, a keyword or a property named twice, and an empty list of types are refused when the
    /// schema is read.
    /// </para>
    /// <para>
    /// As in JSON Schema: a number with a zero fraction (<c>1.0</c>) is an integer; a length counts Unicode characters
    /// (a character outside the basic plane counts once); a <c>pattern</c> matches anywhere in the string unless it
    /// anchors itself. Unlike JSON Schema's ECMA-262, a pattern is a .NET regular expression (culture-invariant, given
    /// 100 ms to match): keep to the syntax both share.
    /// </para>
    /// <para>
    /// Two rules differ from JSON Schema's defaults, on purpose: an argument sent as <c>null</c> is an argument not
    /// sent, and a tool takes no argument its schema does not name unless <c>additionalProperties</c> says otherwise.
    /// An object member whose schema names no <c>properties</c> and says nothing of <c>additionalProperties</c> is
    /// free-form.
    /// </para>
    /// </summary>
    public sealed class IntelligenceToolSchema : ModelBase
    {
        #region Constants

        /// <summary>
        /// The deepest a value may nest.
        /// </summary>
        public const int MAXIMUM_DEPTH = 32;

        /// <summary>
        /// The most characters a call's arguments, or a tool's declared answer, may take, written as JSON.
        /// </summary>
        public const int MAXIMUM_LENGTH = 1_000_000;

        // The arguments of a call that sends none.
        private static readonly JsonElement NO_ARGUMENTS = JsonDocument.Parse("{}").RootElement.Clone();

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

        // The same schema: what was read is never changed, so it is shared.
        private IntelligenceToolSchema(IntelligenceToolSchema schema)
        {
            Json = schema.Json;
            m_root = schema.m_root;
        }

        #endregion

        #region ModelBase

        /// <inheritdoc />
        public override bool Is(ModelBase modelBase, double tolerance = DEFAULT_TOLERANCE)
        {
            return modelBase is IntelligenceToolSchema other && string.Equals(Json, other.Json, StringComparison.Ordinal);
        }

        /// <inheritdoc />
        public override IntelligenceToolSchema Clone()
        {
            return new IntelligenceToolSchema(this);
        }

        #endregion

        #region Functions

        /// <summary>
        /// Why a call's arguments are not what the tool takes.
        /// </summary>
        /// <param name="arguments">The arguments of the call; undefined or null is a call without arguments, an empty object.</param>
        /// <returns>The first problem, in words; null when the tool takes them.</returns>
        public string? WhyNot(JsonElement arguments)
        {
            // No arguments is an empty object, held to all the schema says of the whole.
            if (arguments.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
                return WhyNot(NO_ARGUMENTS);

            if (arguments.ValueKind != JsonValueKind.Object)
                return $"the arguments are {IntelligenceToolJson.Named(IntelligenceToolJson.KindOf(arguments))}; a tool takes an object of named arguments";

            if (arguments.GetRawText().Length > MAXIMUM_LENGTH)
                return $"the arguments are longer than {MAXIMUM_LENGTH:N0} characters";

            // However free-form a member is, the whole is bounded and says each member once.
            if (WhyNotShape(arguments, true) is { } shape)
                return shape;

            // What the schema says of the whole object holds too.
            if (m_root.Types.Count > 0 && !m_root.Types.Contains(IntelligenceToolJson.OBJECT))
                return $"the tool's schema takes {Takes(m_root.Types)}, never an object of named arguments";

            if (m_root.Const is { } only && !IntelligenceToolJson.AreEqual(arguments, only))
                return "the arguments are not the one object the tool takes";

            if (m_root.Enum is { } listed && !listed.Any(candidate => IntelligenceToolJson.AreEqual(arguments, candidate)))
                return "the arguments are none of the objects the tool takes";

            return WhyNotObject(m_root, arguments, "", 1, true);
        }

        /// <summary>
        /// Why a tool's answer is not what its output schema declares.
        /// </summary>
        /// <param name="answer">The answer.</param>
        /// <returns>The first problem, in words; null when the answer is as declared.</returns>
        public string? WhyNotAnswer(JsonElement answer)
        {
            if (answer.GetRawText().Length > MAXIMUM_LENGTH)
                return $"the answer is longer than {MAXIMUM_LENGTH:N0} characters";

            return WhyNotShape(answer, false) ?? WhyNotValue(m_root, answer, "", 1, false);
        }

        private static string? WhyNotObject(IntelligenceToolSchemaNode node, JsonElement value, string path, int depth, bool isArguments)
        {
            // A member said twice was refused with the shape of the whole.
            foreach (var member in value.EnumerateObject())
            {
                var at = Join(path, member.Name);

                // A member sent as null is a member not sent, declared or not: the dispatcher gives the tool none of them,
                // so the tool runs with exactly what was checked.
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
            if (node.TakesOthers == true)
                return node.Others == null ? null : WhyNotValue(node.Others, value, Join(path, name), depth + 1, isArguments);

            var names = string.Join(", ", node.Properties.Select(candidate => candidate.Key));
            if (path.Length == 0 && isArguments)
            {
                return node.Properties.Count == 0
                    ? $"the tool takes no arguments, and '{name}' was sent"
                    : $"the tool takes no argument '{name}'; it takes: {names}";
            }

            // An object that names no members and says nothing of others is free-form.
            if (node.TakesOthers is null && !node.HasProperties)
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
                return $"{subject} is {IntelligenceToolJson.Named(IntelligenceToolJson.KindOf(value))}; it takes {Takes(node.Types)}";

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
            // A number beyond what a decimal holds is compared as a double; one beyond a double is no number to take.
            if (value.TryGetDecimal(out var number))
                return WhyNotBetween(node, number.CompareTo, value, subject);

            if (!value.TryGetDouble(out var large) || !double.IsFinite(large))
                return $"{subject} is {IntelligenceToolJson.Show(value)}, a number too large to take";

            return WhyNotBetween(node, bound => large.CompareTo((double)bound), value, subject);
        }

        private static string? WhyNotBetween(IntelligenceToolSchemaNode node, Func<decimal, int> compare, JsonElement value, string subject)
        {
            var text = IntelligenceToolJson.Show(value);
            if (node.Minimum is { } minimum && compare(minimum) < 0)
                return $"{subject} is {text}; the least it takes is {IntelligenceToolJson.Text(minimum)}";

            if (node.Maximum is { } maximum && compare(maximum) > 0)
                return $"{subject} is {text}; the most it takes is {IntelligenceToolJson.Text(maximum)}";

            if (node.ExclusiveMinimum is { } above && compare(above) <= 0)
                return $"{subject} is {text}; it takes more than {IntelligenceToolJson.Text(above)}";

            if (node.ExclusiveMaximum is { } below && compare(below) >= 0)
                return $"{subject} is {text}; it takes less than {IntelligenceToolJson.Text(below)}";

            return null;
        }

        private static string? WhyNotString(IntelligenceToolSchemaNode node, string text, JsonElement value, string subject)
        {
            var length = IntelligenceToolJson.Length(text);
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

        // The whole value, schema or not: no deeper than the bound, and no object that says a member twice.
        private static string? WhyNotShape(JsonElement value, bool isArguments)
        {
            var pending = new Stack<(JsonElement Value, int Depth, string Path)>();
            pending.Push((value, 1, ""));
            while (pending.Count > 0)
            {
                var (current, depth, path) = pending.Pop();
                if (depth > MAXIMUM_DEPTH)
                    return $"{(isArguments ? "the arguments" : "the answer")} nest deeper than {MAXIMUM_DEPTH} levels";

                if (current.ValueKind == JsonValueKind.Object)
                {
                    var seen = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var member in current.EnumerateObject())
                    {
                        if (!seen.Add(member.Name))
                            return $"{Subject(Join(path, member.Name), isArguments)} is given twice";

                        pending.Push((member.Value, depth + 1, Join(path, member.Name)));
                    }
                }
                else if (current.ValueKind == JsonValueKind.Array)
                {
                    var index = 0;
                    foreach (var item in current.EnumerateArray())
                        pending.Push((item, depth + 1, $"{path}[{index++}]"));
                }
            }

            return null;
        }

        // The types a value may be, as a refusal says them; null is a value not sent, and is said only when it is all.
        private static string Takes(IReadOnlyCollection<string> types)
        {
            var named = types.Where(type => type != IntelligenceToolJson.NULL).Select(IntelligenceToolJson.Named).ToList();
            return named.Count == 0 ? "only null" : string.Join(" or ", named);
        }

        private static string Join(string path, string name)
        {
            return path.Length == 0 ? name : $"{path}.{name}";
        }

        private static string Subject(string path, bool isArguments)
        {
            if (isArguments)
                return path.Length == 0 ? "the arguments" : $"the argument '{path}'";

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
