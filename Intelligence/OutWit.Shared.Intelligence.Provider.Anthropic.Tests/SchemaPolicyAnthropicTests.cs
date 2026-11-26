using System.Text.Json.Nodes;

namespace OutWit.Shared.Intelligence.Provider.Anthropic.Tests
{
    /// <summary>
    /// An answer's schema as Claude's structured outputs take it: each object closed, oneOf read as anyOf, every
    /// constraint Claude refuses left out and said in the description, the formats it knows kept, the caller's schema
    /// unchanged.
    /// </summary>
    [TestFixture]
    public sealed class SchemaPolicyAnthropicTests
    {
        #region Tests

        [Test]
        public void EveryObjectIsClosedWhereverItIsTest()
        {
            var schema = Parse("""
                {"type":"object","properties":{"a":{"type":"object","properties":{}},"b":{"anyOf":[{"type":["object","null"]},{"type":"string"}]}},
                 "$defs":{"d":{"type":"object"}},"definitions":{"e":{"properties":{"x":{"type":"integer"}}}}}
                """);

            var cut = SchemaPolicyAnthropic.Cut(schema).ToJsonString();

            Assert.That(cut.Split("\"additionalProperties\":false").Length - 1, Is.EqualTo(5), "the root, a, the object under anyOf, d and e");
        }

        [Test]
        public void WhatClaudeRefusesIsSaidInTheDescriptionTest()
        {
            var schema = Parse("""
                {"type":"object","properties":{
                  "n":{"type":"integer","minimum":0,"maximum":9,"description":"a digit"},
                  "s":{"type":"string","minLength":1,"pattern":"^a+$","format":"phone"},
                  "when":{"type":"string","format":"date-time"},
                  "list":{"type":"array","minItems":1,"maxItems":3,"items":{"type":"string"}},
                  "many":{"type":"array","minItems":2,"items":{"type":"string"}}}}
                """);

            var cut = SchemaPolicyAnthropic.Cut(schema)["properties"]!;

            Assert.Multiple(() =>
            {
                Assert.That(cut["n"]!["description"]!.GetValue<string>(), Is.EqualTo("a digit\n\n{minimum: 0, maximum: 9}"));
                Assert.That(cut["s"]!["description"]!.GetValue<string>(), Is.EqualTo("{minLength: 1, pattern: \"^a+$\", format: \"phone\"}"));
                Assert.That(cut["when"]!["format"]!.GetValue<string>(), Is.EqualTo("date-time"), "a format Claude knows stays");
                Assert.That(cut["list"]!["minItems"]!.GetValue<int>(), Is.EqualTo(1), "a minimum of 1 is Claude's");
                Assert.That(cut["list"]!["description"]!.GetValue<string>(), Is.EqualTo("{maxItems: 3}"));
                Assert.That(cut["many"]!.AsObject().ContainsKey("minItems"), Is.False);
                Assert.That(cut["many"]!["description"]!.GetValue<string>(), Is.EqualTo("{minItems: 2}"));
            });
        }

        [Test]
        public void OneOfIsReadAsAnyOfAndNotIsSaidTest()
        {
            var schema = Parse("""{"oneOf":[{"type":"string"},{"type":"integer"}],"not":{"type":"null"}}""");

            var cut = SchemaPolicyAnthropic.Cut(schema);

            Assert.Multiple(() =>
            {
                Assert.That(cut.ContainsKey("oneOf"), Is.False);
                Assert.That(cut["anyOf"]!.AsArray(), Has.Count.EqualTo(2));
                Assert.That(cut["description"]!.GetValue<string>(), Is.EqualTo("{not: {\"type\":\"null\"}}"));
            });
        }

        [Test]
        public void TheCallersSchemaIsNotChangedTest()
        {
            var schema = Parse("""{"type":"array","minItems":8,"maxItems":8,"items":{"type":"object","properties":{}}}""");
            var before = schema.ToJsonString();

            SchemaPolicyAnthropic.Cut(schema);

            Assert.That(schema.ToJsonString(), Is.EqualTo(before));
        }

        #endregion

        #region Tools

        private static JsonObject Parse(string json)
        {
            return JsonNode.Parse(json)!.AsObject();
        }

        #endregion
    }
}
