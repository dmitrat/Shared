using System;
using System.Globalization;
using System.Linq;
using System.Text.Json;

namespace OutWit.Shared.Intelligence.Tools
{
    /// <summary>
    /// What the validator says of JSON values: their kind in a schema's words, how a refusal names them, and when two
    /// values are the same value.
    /// </summary>
    internal static class IntelligenceToolJson
    {
        #region Constants

        public const string INTEGER = "integer";

        public const string NUMBER = "number";

        public const string STRING = "string";

        public const string BOOLEAN = "boolean";

        public const string OBJECT = "object";

        public const string ARRAY = "array";

        public const string NULL = "null";

        private const int SHOWN_LENGTH = 60;

        #endregion

        #region Functions

        /// <summary>
        /// Whether a value is of a schema's type.
        /// </summary>
        public static bool Is(JsonElement value, string type)
        {
            return type switch
            {
                STRING => value.ValueKind == JsonValueKind.String,
                BOOLEAN => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
                NUMBER => value.ValueKind == JsonValueKind.Number,
                INTEGER => IsWhole(value),
                OBJECT => value.ValueKind == JsonValueKind.Object,
                ARRAY => value.ValueKind == JsonValueKind.Array,
                NULL => value.ValueKind == JsonValueKind.Null,
                _ => false
            };
        }

        /// <summary>
        /// Whether a name is one of JSON Schema's types.
        /// </summary>
        public static bool IsType(string type)
        {
            return type is STRING or BOOLEAN or NUMBER or INTEGER or OBJECT or ARRAY or NULL;
        }

        /// <summary>
        /// A value's kind in a schema's words: a whole number is an integer.
        /// </summary>
        public static string KindOf(JsonElement value)
        {
            return value.ValueKind switch
            {
                JsonValueKind.String => STRING,
                JsonValueKind.True or JsonValueKind.False => BOOLEAN,
                JsonValueKind.Number => IsWhole(value) ? INTEGER : NUMBER,
                JsonValueKind.Object => OBJECT,
                JsonValueKind.Array => ARRAY,
                _ => NULL
            };
        }

        /// <summary>
        /// A type with its article, as a refusal says it.
        /// </summary>
        public static string Named(string type)
        {
            return type switch
            {
                INTEGER => "an integer",
                NUMBER => "a number",
                STRING => "a string",
                BOOLEAN => "true or false",
                OBJECT => "an object",
                ARRAY => "an array",
                _ => type
            };
        }

        /// <summary>
        /// A value as a refusal shows it: a string quoted and cut, a number as written, a container by its kind.
        /// </summary>
        public static string Show(JsonElement value)
        {
            return value.ValueKind switch
            {
                JsonValueKind.String => $"'{Cut(value.GetString() ?? "")}'",
                JsonValueKind.Number => value.GetRawText(),
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                JsonValueKind.Null => NULL,
                _ => Named(KindOf(value))
            };
        }

        /// <summary>
        /// A number as a refusal says it.
        /// </summary>
        public static string Text(decimal number)
        {
            return number.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Whether two values are the same value: numbers by their value, objects whatever the order of their members.
        /// </summary>
        public static bool AreEqual(JsonElement left, JsonElement right)
        {
            if (left.ValueKind == JsonValueKind.Number && right.ValueKind == JsonValueKind.Number)
            {
                return left.TryGetDecimal(out var leftNumber) && right.TryGetDecimal(out var rightNumber)
                    ? leftNumber == rightNumber
                    : string.Equals(left.GetRawText(), right.GetRawText(), StringComparison.Ordinal);
            }

            if (left.ValueKind != right.ValueKind)
                return false;

            switch (left.ValueKind)
            {
                case JsonValueKind.String:
                    return string.Equals(left.GetString(), right.GetString(), StringComparison.Ordinal);

                case JsonValueKind.Array:
                    return left.GetArrayLength() == right.GetArrayLength() &&
                           left.EnumerateArray().Zip(right.EnumerateArray()).All(pair => AreEqual(pair.First, pair.Second));

                case JsonValueKind.Object:
                    var leftMembers = left.EnumerateObject().ToList();
                    var rightMembers = right.EnumerateObject().ToList();
                    return leftMembers.Count == rightMembers.Count &&
                           leftMembers.All(member => rightMembers.Any(other => string.Equals(other.Name, member.Name, StringComparison.Ordinal) && AreEqual(member.Value, other.Value)));

                default:
                    return true;
            }
        }

        private static bool IsWhole(JsonElement value)
        {
            return value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var number) && number == decimal.Truncate(number);
        }

        private static string Cut(string text)
        {
            return text.Length <= SHOWN_LENGTH ? text : text[..SHOWN_LENGTH] + "…";
        }

        #endregion
    }
}
