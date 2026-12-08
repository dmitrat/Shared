using System.Collections.Generic;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OutWit.Shared.Intelligence.Tools.Schema
{
    /// <summary>
    /// One schema of a tool's schema, read: what a value at its place may be. Made by
    /// <see cref="IntelligenceToolSchemaReader"/>, held by <see cref="IntelligenceToolSchema"/>.
    /// </summary>
    internal sealed class IntelligenceToolSchemaNode
    {
        #region Properties

        /// <summary>The JSON types a value may be; empty when the schema names none.</summary>
        public List<string> Types { get; } = [];

        /// <summary>Whether the schema has <c>properties</c> at all: an object schema without them is free-form.</summary>
        public bool HasProperties { get; set; }

        /// <summary>The members an object names, in the schema's order.</summary>
        public List<KeyValuePair<string, IntelligenceToolSchemaNode>> Properties { get; } = [];

        /// <summary>The members an object must have.</summary>
        public List<string> Required { get; } = [];

        /// <summary>Whether an object takes members the schema does not name; null when the schema does not say.</summary>
        public bool? TakesOthers { get; set; }

        /// <summary>What the members the schema does not name must be, when it says.</summary>
        public IntelligenceToolSchemaNode? Others { get; set; }

        /// <summary>The values a value must be one of.</summary>
        public List<JsonElement>? Enum { get; set; }

        /// <summary>The one value a value must be.</summary>
        public JsonElement? Const { get; set; }

        /// <summary>The least a number may be.</summary>
        public decimal? Minimum { get; set; }

        /// <summary>The most a number may be.</summary>
        public decimal? Maximum { get; set; }

        /// <summary>What a number must be more than.</summary>
        public decimal? ExclusiveMinimum { get; set; }

        /// <summary>What a number must be less than.</summary>
        public decimal? ExclusiveMaximum { get; set; }

        /// <summary>The fewest characters a string may have.</summary>
        public int? MinLength { get; set; }

        /// <summary>The most characters a string may have.</summary>
        public int? MaxLength { get; set; }

        /// <summary>The pattern a string must match.</summary>
        public Regex? Pattern { get; set; }

        /// <summary>What each item of an array must be.</summary>
        public IntelligenceToolSchemaNode? Items { get; set; }

        /// <summary>The fewest items an array may have.</summary>
        public int? MinItems { get; set; }

        /// <summary>The most items an array may have.</summary>
        public int? MaxItems { get; set; }

        #endregion
    }
}
