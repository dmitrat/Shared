using System.Text.Json;
using OutWit.Shared.Intelligence.Tools.Exceptions;
using OutWit.Shared.Intelligence.Tools.Schema;

namespace OutWit.Shared.Intelligence.Tools.Tests.Schema;

/// <summary>
/// A tool's schema as the gate of its calls: what the schema names is taken, and a call with an argument the tool
/// does not take, a value of another type, a number outside its bounds, a value not listed, a member missing or one
/// given twice is refused in words that say which and why. What the schema says is held whole, at any depth.
/// </summary>
[TestFixture]
public class IntelligenceToolSchemaTests
{
    #region Constants

    private const string SCHEMA = """
        {
          "type": "object",
          "properties": {
            "job": { "type": "string" },
            "waitSeconds": { "type": "integer", "minimum": 0, "maximum": 600 },
            "threshold": { "type": "number", "minimum": 0, "maximum": 1 },
            "open": { "type": "boolean" },
            "responses": { "type": "array" },
            "inline": { "type": "object" },
            "limit": { "type": ["integer", "null"] },
            "anything": { "description": "No type stated." }
          },
          "required": ["job"]
        }
        """;

    private const string SHAPES = """
        {
          "type": "object",
          "properties": {
            "on": { "type": "string", "enum": ["machine", "server"] },
            "ranks": { "type": "integer", "enum": [1, 2, 4, 8] },
            "mode": { "const": "fast" },
            "name": { "type": "string", "minLength": 2, "maxLength": 5, "pattern": "^[a-z]+$" },
            "share": { "type": "number", "exclusiveMinimum": 0, "exclusiveMaximum": 1 },
            "ids": { "type": "array", "items": { "type": "string" }, "minItems": 1, "maxItems": 3 },
            "normal": {
              "type": "object",
              "properties": { "mean": { "type": "string" }, "sigma": { "type": "string" } },
              "required": ["mean", "sigma"]
            },
            "notes": { "type": "object", "additionalProperties": { "type": "string" } }
          }
        }
        """;

    #endregion

    #region Taken Tests

    [TestCase("""{ "job": "j1" }""")]
    [TestCase("""{ "job": "j1", "waitSeconds": 0 }""")]
    [TestCase("""{ "job": "j1", "waitSeconds": 600 }""")]
    [TestCase("""{ "job": "j1", "waitSeconds": 30.0 }""", Description = "a whole number written with a point is a whole number")]
    [TestCase("""{ "job": "j1", "threshold": 0.85 }""")]
    [TestCase("""{ "job": "j1", "threshold": 1 }""", Description = "an integer is a number")]
    [TestCase("""{ "job": "j1", "open": false, "responses": ["a"], "inline": { "any": ["member", 1] } }""", Description = "an object without named members is free-form")]
    [TestCase("""{ "job": "j1", "limit": 5 }""")]
    [TestCase("""{ "job": "j1", "waitSeconds": null, "nothing": null }""", Description = "an argument sent as null is an argument not sent")]
    [TestCase("""{ "job": "j1", "anything": 1 }""")]
    [TestCase("""{ "job": "j1", "anything": "text" }""")]
    public void WhatTheSchemaNamesIsTakenTest(string arguments)
    {
        Assert.That(WhyNot(SCHEMA, arguments), Is.Null);
    }

    [TestCase("""{ "on": "server", "ranks": 4, "mode": "fast" }""")]
    [TestCase("""{ "ranks": 4.0 }""", Description = "a listed number is the same number however it is written")]
    [TestCase("""{ "name": "ab", "share": 0.5 }""")]
    [TestCase("""{ "ids": ["a", "b", "c"] }""")]
    [TestCase("""{ "normal": { "mean": "1", "sigma": "0.1" } }""")]
    [TestCase("""{ "notes": { "first": "a", "second": "b" } }""")]
    public void WhatTheShapesAllowIsTakenTest(string arguments)
    {
        Assert.That(WhyNot(SHAPES, arguments), Is.Null);
    }

    [Test]
    public void NoArgumentsAreTakenWhenNoneIsRequiredTest()
    {
        var schema = new IntelligenceToolSchema(SHAPES);

        Assert.Multiple(() =>
        {
            Assert.That(schema.WhyNot(default), Is.Null, "a call without arguments");
            Assert.That(WhyNot(SHAPES, "null"), Is.Null);
            Assert.That(WhyNot(SHAPES, "{ }"), Is.Null);
        });
    }

    #endregion

    #region Refusal Tests

    [Test]
    public void AnArgumentTheToolDoesNotTakeIsNamedWithThoseItTakesTest()
    {
        Assert.That(WhyNot(SCHEMA, """{ "job": "j1", "startAt": "22:00" }"""),
            Is.EqualTo("the tool takes no argument 'startAt'; it takes: job, waitSeconds, threshold, open, responses, inline, limit, anything"));
    }

    [Test]
    public void AnArgumentsNameIsHeldToItsLettersTest()
    {
        Assert.That(WhyNot(SCHEMA, """{ "Job": "j1" }"""), Does.StartWith("the tool takes no argument 'Job'"), "a name in another case is another name, as JSON has it");
    }

    [TestCase("""{ "waitSeconds": "600" }""", "the argument 'waitSeconds' is a string; it takes an integer")]
    [TestCase("""{ "waitSeconds": 1.5 }""", "the argument 'waitSeconds' is a number; it takes an integer")]
    [TestCase("""{ "waitSeconds": true }""", "the argument 'waitSeconds' is true or false; it takes an integer")]
    [TestCase("""{ "job": 7 }""", "the argument 'job' is an integer; it takes a string")]
    [TestCase("""{ "job": ["j1"] }""", "the argument 'job' is an array; it takes a string")]
    [TestCase("""{ "threshold": "0.9" }""", "the argument 'threshold' is a string; it takes a number")]
    [TestCase("""{ "open": "true" }""", "the argument 'open' is a string; it takes true or false")]
    [TestCase("""{ "open": 1 }""", "the argument 'open' is an integer; it takes true or false")]
    [TestCase("""{ "responses": "a" }""", "the argument 'responses' is a string; it takes an array")]
    [TestCase("""{ "inline": "{}" }""", "the argument 'inline' is a string; it takes an object")]
    [TestCase("""{ "limit": "5" }""", "the argument 'limit' is a string; it takes an integer")]
    public void AValueOfAnotherTypeIsRefusedByBothNamesTest(string arguments, string why)
    {
        Assert.That(WhyNot(SCHEMA, arguments), Is.EqualTo(why));
    }

    [TestCase("""{ "waitSeconds": -1 }""", "the argument 'waitSeconds' is -1; the least it takes is 0")]
    [TestCase("""{ "waitSeconds": 601 }""", "the argument 'waitSeconds' is 601; the most it takes is 600")]
    [TestCase("""{ "threshold": 1.01 }""", "the argument 'threshold' is 1.01; the most it takes is 1")]
    [TestCase("""{ "threshold": -0.5 }""", "the argument 'threshold' is -0.5; the least it takes is 0")]
    public void ANumberOutsideItsBoundsIsRefusedNotBentTest(string arguments, string why)
    {
        Assert.That(WhyNot(SCHEMA, arguments), Is.EqualTo(why));
    }

    [TestCase("""[ "j1" ]""", "the arguments are an array; a tool takes an object of named arguments")]
    [TestCase("\"j1\"", "the arguments are a string; a tool takes an object of named arguments")]
    public void ArgumentsThatAreNoObjectAreRefusedTest(string arguments, string why)
    {
        Assert.That(WhyNot(SCHEMA, arguments), Is.EqualTo(why));
    }

    [Test]
    public void TheFirstMistakeIsTheOneSaidTest()
    {
        Assert.That(WhyNot(SCHEMA, """{ "waitSeconds": "soon", "startAt": "22:00" }"""), Is.EqualTo("the argument 'waitSeconds' is a string; it takes an integer"));
    }

    [TestCase("""{ }""")]
    [TestCase("""{ "job": null }""", Description = "null is not sent")]
    [TestCase("""{ "threshold": 0.5 }""")]
    [TestCase("null")]
    public void AnArgumentTheToolRequiresIsRequiredTest(string arguments)
    {
        Assert.That(WhyNot(SCHEMA, arguments), Is.EqualTo("the argument 'job' is required"));
    }

    [TestCase("""{ "on": "Machine" }""", "the argument 'on' is 'Machine'; it takes one of: 'machine', 'server'")]
    [TestCase("""{ "ranks": 3 }""", "the argument 'ranks' is 3; it takes one of: 1, 2, 4, 8")]
    [TestCase("""{ "mode": "slow" }""", "the argument 'mode' is 'slow'; it takes only 'fast'")]
    [TestCase("""{ "name": "a" }""", "the argument 'name' has 1 character; it takes at least 2")]
    [TestCase("""{ "name": "abcdef" }""", "the argument 'name' has 6 characters; it takes at most 5")]
    [TestCase("""{ "name": "ab1" }""", "the argument 'name' is 'ab1'; it does not match the pattern ^[a-z]+$")]
    [TestCase("""{ "share": 0 }""", "the argument 'share' is 0; it takes more than 0")]
    [TestCase("""{ "share": 1 }""", "the argument 'share' is 1; it takes less than 1")]
    [TestCase("""{ "ids": [] }""", "the argument 'ids' has 0 items; it takes at least 1")]
    [TestCase("""{ "ids": ["a", "b", "c", "d"] }""", "the argument 'ids' has 4 items; it takes at most 3")]
    [TestCase("""{ "ids": ["a", 2] }""", "the argument 'ids[1]' is an integer; it takes a string")]
    [TestCase("""{ "normal": { "mean": "1" } }""", "the argument 'normal.sigma' is required")]
    [TestCase("""{ "normal": { "mean": 1, "sigma": "0.1" } }""", "the argument 'normal.mean' is an integer; it takes a string")]
    [TestCase("""{ "normal": { "mean": "1", "sigma": "0.1", "skew": "0" } }""", "the argument 'normal' has no member 'skew'; it has: mean, sigma")]
    [TestCase("""{ "notes": { "first": 1 } }""", "the argument 'notes.first' is an integer; it takes a string")]
    public void WhatTheShapesDoNotAllowIsRefusedTest(string arguments, string why)
    {
        Assert.That(WhyNot(SHAPES, arguments), Is.EqualTo(why));
    }

    [Test]
    public void AnArgumentGivenTwiceIsRefusedTest()
    {
        Assert.That(WhyNot(SCHEMA, """{ "job": "j1", "job": "j2" }"""), Is.EqualTo("the argument 'job' is given twice"));
    }

    [Test]
    public void ArgumentsNestedTooDeepAreRefusedHoweverFreeTheirFormTest()
    {
        const string FREE = """{ "type": "object", "properties": { "inline": { "type": "object" } } }""";

        Assert.Multiple(() =>
        {
            Assert.That(WhyNot(FREE, $$"""{ "inline": {{NestedValue(IntelligenceToolSchema.MAXIMUM_DEPTH - 2)}} }"""), Is.Null);
            Assert.That(WhyNot(FREE, $$"""{ "inline": {{NestedValue(IntelligenceToolSchema.MAXIMUM_DEPTH)}} }"""),
                Is.EqualTo($"the arguments nest deeper than {IntelligenceToolSchema.MAXIMUM_DEPTH} levels"));
        });
    }

    [Test]
    public void ArgumentsTooLongAreRefusedTest()
    {
        var text = new string('x', IntelligenceToolSchema.MAXIMUM_LENGTH);

        Assert.That(WhyNot("""{ "type": "object", "properties": { "job": { "type": "string" } } }""", $$"""{ "job": "{{text}}" }"""),
            Is.EqualTo($"the arguments are longer than {IntelligenceToolSchema.MAXIMUM_LENGTH:N0} characters"));
    }

    #endregion

    #region Shape Tests

    [TestCase("""{ "type": "object" }""")]
    [TestCase("""{ "type": "object", "properties": { } }""")]
    [TestCase("")]
    public void AToolWithoutArgumentsTakesNoneTest(string schema)
    {
        Assert.Multiple(() =>
        {
            Assert.That(WhyNot(schema, "{ }"), Is.Null);
            Assert.That(WhyNot(schema, """{ "force": true }"""), Is.EqualTo("the tool takes no arguments, and 'force' was sent"));
        });
    }

    [Test]
    public void ASchemaThatSaysItTakesOthersTakesThemTest()
    {
        const string OPEN = """{ "type": "object", "properties": { "job": { "type": "string" } }, "additionalProperties": true }""";

        Assert.Multiple(() =>
        {
            Assert.That(WhyNot(OPEN, """{ "job": "j1", "note": 5 }"""), Is.Null);
            Assert.That(WhyNot(OPEN, """{ "job": 5 }"""), Is.EqualTo("the argument 'job' is an integer; it takes a string"), "what it names is still held");
        });
    }

    [TestCase("""{ "type": "object", "properties": { "when": { "type": "instant" } } }""", "the schema of 'when' names the type 'instant', which JSON Schema does not have")]
    [TestCase("""{ "type": "object", "oneOf": [ { "required": ["a"] } ] }""", "the schema uses 'oneOf', which is not checked here")]
    [TestCase("""{ "type": "object", "properties": { "a": { "type": "string", "format": "date" }, "b": { "anyOf": [] } } }""", "the schema of 'b' uses 'anyOf', which is not checked here")]
    [TestCase("""{ "type": "object", "required": "a" }""", "the schema has 'required' that is not an array of names")]
    [TestCase("""{ "type": "object", "properties": { "a": { "enum": [] } } }""", "the schema of 'a' has an 'enum' that is not a list of values")]
    [TestCase("""{ "type": "object", "properties": { "a": { "minLength": -1 } } }""", "the schema of 'a' has a 'minLength' that is not a count")]
    [TestCase("""{ "type": "object", "properties": { "a": { "pattern": "([" } } }""", "the schema of 'a' has a 'pattern' that is no regular expression")]
    [TestCase("""{ "type": "object", "properties": { "a": true } }""", "the schema of 'a' is not a schema object")]
    public void ASchemaThatPromisesWhatIsNotHeldIsRefusedWhenReadTest(string schema, string why)
    {
        Assert.That(() => new IntelligenceToolSchema(schema), Throws.TypeOf<IntelligenceToolSchemaException>().With.Message.StartsWith(why));
    }

    [Test]
    public void ASchemaThatIsNotJsonIsNoSchemaTest()
    {
        Assert.That(() => new IntelligenceToolSchema("{ not json"),
            Throws.TypeOf<IntelligenceToolSchemaException>().With.Message.StartsWith("the schema is not JSON").And.InnerException.InstanceOf<JsonException>());
    }

    [Test]
    public void AnswersAreHeldToTheirSchemaTest()
    {
        var schema = new IntelligenceToolSchema("""{ "type": "object", "properties": { "count": { "type": "integer" } }, "required": ["count"] }""");

        Assert.Multiple(() =>
        {
            Assert.That(schema.WhyNotAnswer(Parse("""{ "count": 3 }""")), Is.Null);
            Assert.That(schema.WhyNotAnswer(Parse("""{ "count": "3" }""")), Is.EqualTo("the answer's 'count' is a string; it takes an integer"));
            Assert.That(schema.WhyNotAnswer(Parse("""{ }""")), Is.EqualTo("the answer's 'count' is required"));
            Assert.That(schema.WhyNotAnswer(Parse("""[ 3 ]""")), Is.EqualTo("the answer is an array; it takes an object"));
        });
    }

    #endregion

    #region Edge Tests

    [Test]
    public void ANumberBeyondADecimalIsStillHeldToItsBoundsTest()
    {
        const string BOUNDED = """{ "type": "object", "properties": { "n": { "type": "number", "maximum": 10 }, "i": { "type": "integer" } } }""";

        Assert.Multiple(() =>
        {
            Assert.That(WhyNot(BOUNDED, """{ "n": 1e300 }"""), Is.EqualTo("the argument 'n' is 1e300; the most it takes is 10"));
            Assert.That(WhyNot(BOUNDED, """{ "n": -1e300 }"""), Is.Null);
            Assert.That(WhyNot(BOUNDED, """{ "n": 1e400 }"""), Is.EqualTo("the argument 'n' is 1e400, a number too large to take"));
            Assert.That(WhyNot(BOUNDED, """{ "i": 1e30 }"""), Is.Null, "a whole number beyond a decimal is an integer");
            Assert.That(WhyNot(BOUNDED, """{ "i": 1.0 }"""), Is.Null, "a zero fraction is an integer, as in JSON Schema");
            Assert.That(WhyNot(BOUNDED, """{ "i": 1.5 }"""), Is.EqualTo("the argument 'i' is a number; it takes an integer"));
        });
    }

    [Test]
    public void AnObjectThatSaysItTakesNoOthersTakesNoneTest()
    {
        const string CLOSED = """{ "type": "object", "properties": { "closed": { "type": "object", "additionalProperties": false }, "free": { "type": "object" } } }""";

        Assert.Multiple(() =>
        {
            Assert.That(WhyNot(CLOSED, """{ "closed": { "x": 1 } }"""), Is.EqualTo("the argument 'closed' has no members, and 'x' was sent"));
            Assert.That(WhyNot(CLOSED, """{ "closed": { }, "free": { "x": 1 } }"""), Is.Null, "an object that says nothing of others is free-form");
        });
    }

    [TestCase("""{ "type": "string" }""", "the tool's schema takes a string, never an object of named arguments")]
    [TestCase("""{ "type": "object", "const": { "mode": "fast" } }""", "the arguments are not the one object the tool takes")]
    [TestCase("""{ "type": "object", "enum": [ { "mode": "fast" }, { "mode": "slow" } ] }""", "the arguments are none of the objects the tool takes")]
    public void WhatTheSchemaSaysOfTheWholeHoldsTest(string schema, string why)
    {
        Assert.That(WhyNot(schema, """{ "mode": "medium" }"""), Is.EqualTo(why));
    }

    [TestCase("""{ "type": "object", "type": "string" }""", "the schema says 'type' twice")]
    [TestCase("""{ "type": "object", "properties": { "a": { }, "a": { "type": "string" } } }""", "the schema names the property 'a' twice")]
    [TestCase("""{ "type": "object", "properties": { "a": { "type": [] } } }""", "the schema of 'a' has a 'type' that lists no type")]
    public void ASchemaThatSaysAThingTwiceOrNothingIsRefusedTest(string schema, string why)
    {
        Assert.That(() => new IntelligenceToolSchema(schema), Throws.TypeOf<IntelligenceToolSchemaException>().With.Message.StartsWith(why));
    }

    [Test]
    public void ALengthCountsCharactersNotHalvesTest()
    {
        const string SHORT = """{ "type": "object", "properties": { "icon": { "type": "string", "maxLength": 2 } } }""";

        Assert.Multiple(() =>
        {
            Assert.That(WhyNot(SHORT, """{ "icon": "😀😀" }"""), Is.Null);
            Assert.That(WhyNot(SHORT, """{ "icon": "😀😀😀" }"""), Is.EqualTo("the argument 'icon' has 3 characters; it takes at most 2"));
        });
    }

    [Test]
    public void AMemberGivenTwiceIsRefusedHoweverFreeItsPlaceTest()
    {
        const string FREE = """{ "type": "object", "properties": { "inline": { "type": "object" } } }""";
        var schema = new IntelligenceToolSchema(FREE);

        Assert.Multiple(() =>
        {
            Assert.That(WhyNot(FREE, """{ "inline": { "deep": { "x": 1, "x": 2 } } }"""), Is.EqualTo("the argument 'inline.deep.x' is given twice"));
            Assert.That(schema.WhyNotAnswer(Parse("""{ "inline": 1, "inline": 2 }""")), Is.EqualTo("the answer's 'inline' is given twice"));
        });
    }

    [Test]
    public void AValueOnlyNullMayBeIsSaidSoTest()
    {
        const string NULLS = """{ "type": "object", "properties": { "list": { "type": "array", "items": { "type": "null" } } } }""";

        Assert.That(WhyNot(NULLS, """{ "list": [ "x" ] }"""), Is.EqualTo("the argument 'list[0]' is a string; it takes only null"));
    }

    #endregion

    #region Tools

    private static string? WhyNot(string schema, string arguments)
    {
        using var document = JsonDocument.Parse(arguments);
        return new IntelligenceToolSchema(schema).WhyNot(document.RootElement);
    }

    private static JsonElement Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static string NestedValue(int depth)
    {
        var value = "{ }";
        for (var level = 0; level < depth; level++)
            value = $"{{ \"a\": {value} }}";

        return value;
    }

    #endregion
}
