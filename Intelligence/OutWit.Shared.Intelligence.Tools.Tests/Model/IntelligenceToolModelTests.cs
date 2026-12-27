using System.Text.Json;
using OutWit.Shared.Intelligence.Tools.Model;
using OutWit.Shared.Intelligence.Tools.Schema;
using OutWit.Shared.Intelligence.Tools.Utils;

namespace OutWit.Shared.Intelligence.Tools.Tests.Model;

/// <summary>
/// The data of the tools: compared by value, copied deep, names held to their rules, results made only as they can be.
/// </summary>
[TestFixture]
public class IntelligenceToolModelTests
{
    #region Name Tests

    [TestCase("verify_run", true)]
    [TestCase("a-b_C9", true)]
    [TestCase("", false)]
    [TestCase(null, false)]
    [TestCase("with space", false)]
    [TestCase("dot.ted", false)]
    [TestCase("name\n", false)]
    public void ANameIsAToolNameByItsLettersTest(string? name, bool isValid)
    {
        Assert.That(IntelligenceToolName.IsValid(name), Is.EqualTo(isValid));
    }

    [Test]
    public void ANameOfSixtyFiveIsTooLongTest()
    {
        Assert.Multiple(() =>
        {
            Assert.That(IntelligenceToolName.IsValid(new string('a', IntelligenceToolName.MAXIMUM_LENGTH)), Is.True);
            Assert.That(IntelligenceToolName.IsValid(new string('a', IntelligenceToolName.MAXIMUM_LENGTH + 1)), Is.False);
        });
    }

    #endregion

    #region Definition Tests

    [Test]
    public void ADefinitionIsComparedByValueAndCopiedTest()
    {
        var definition = new IntelligenceToolDefinition
        {
            Owner = "verify", Name = "verify_run", Version = "2", Title = "Run", Description = "Runs.", InputSchema = "{\"type\":\"object\"}",
            OutputSchema = "{\"type\":\"object\"}", Effect = IntelligenceToolEffect.Compute, DataClass = IntelligenceToolDataClass.Confidential,
            Affinity = IntelligenceToolAffinity.Background, Replay = IntelligenceToolReplay.NonIdempotent, MaximumTime = TimeSpan.FromMinutes(5), Group = "checks", IsDeferred = true
        };
        var copy = definition.Clone();

        Assert.Multiple(() =>
        {
            Assert.That(copy.Is(definition), Is.True);
            Assert.That(copy, Is.Not.SameAs(definition));
            Assert.That((copy.MaximumTime, copy.Group, copy.IsDeferred), Is.EqualTo(((TimeSpan?)TimeSpan.FromMinutes(5), "checks", true)));
            copy.IsDeferred = false;
            Assert.That(copy.Is(definition), Is.False);
            copy.IsDeferred = true;
            copy.Group = "";
            Assert.That(copy.Is(definition), Is.False);
            copy.Group = "checks";
            Assert.That(copy.Is(definition), Is.True);
            copy.Replay = IntelligenceToolReplay.Idempotent;
            Assert.That(copy.Is(definition), Is.False);
        });
    }

    [Test]
    public void ADefinitionSaysWhatIsWrongWithItTest()
    {
        Assert.Multiple(() =>
        {
            Assert.That(new IntelligenceToolDefinition { Name = "ok" }.Problem(), Is.Null);
            Assert.That(new IntelligenceToolDefinition { Name = "not ok" }.Problem(), Does.StartWith("'not ok' is not a tool name"));
            Assert.That(new IntelligenceToolDefinition { Name = "ok", Effect = (IntelligenceToolEffect)99 }.Problem(), Does.Contain("do not have"));
        });
    }

    #endregion

    #region Result Tests

    [Test]
    public void AResultIsComparedByValueAndCopiedDeepTest()
    {
        var result = IntelligenceToolResult.Succeeded(JsonSerializer.SerializeToElement(new { b = 2, a = 1 }));
        result.Tool = "run";
        var copy = result.Clone();
        var reordered = IntelligenceToolResult.Succeeded(JsonSerializer.SerializeToElement(new { a = 1, b = 2 }));
        reordered.Tool = "run";
        reordered.InvocationId = result.InvocationId;

        Assert.Multiple(() =>
        {
            Assert.That(copy.Is(result), Is.True);
            Assert.That(copy.Parts[0], Is.Not.SameAs(result.Parts[0]));
            Assert.That(reordered.Is(result), Is.True, "an object is the same whatever the order of its members");
            Assert.That(IntelligenceToolResult.Succeeded("text").Is(result), Is.False);
        });
    }

    [Test]
    public void AJsonPartOutlivesItsDocumentTest()
    {
        IntelligenceToolResult result;
        using (var document = JsonDocument.Parse("""{ "job": "j1" }"""))
            result = IntelligenceToolResult.Succeeded(document.RootElement);

        Assert.That(result.Json!.Value.GetProperty("job").GetString(), Is.EqualTo("j1"));
    }

    [Test]
    public void AnImageIsComparedByValueAndCopiedTest()
    {
        byte[] bytes = [1, 2, 3];
        var image = new IntelligenceToolImagePart(bytes, "image/png", "A chart");
        bytes[0] = 9;

        Assert.Multiple(() =>
        {
            Assert.That(image.Data, Is.EqualTo(new byte[] { 1, 2, 3 }), "copied");
            Assert.That(image.Clone().Is(image), Is.True);
            Assert.That(image.Clone().Data, Is.Not.SameAs(image.Data));
            Assert.That(image.Is(new IntelligenceToolImagePart([1, 2, 4], "image/png", "A chart")), Is.False);
            Assert.That(image.Is(new IntelligenceToolImagePart([1, 2, 3], "image/jpeg", "A chart")), Is.False);
            Assert.That(image.Is(new IntelligenceToolImagePart([1, 2, 3], "image/png", "A page")), Is.False);
        });
    }

    [Test]
    public void AnImageSaysWhatItShowsTest()
    {
        Assert.Multiple(() =>
        {
            Assert.That(() => new IntelligenceToolImagePart([], "image/png", "A chart"), Throws.ArgumentException);
            Assert.That(() => new IntelligenceToolImagePart([1], " ", "A chart"), Throws.ArgumentException);
            Assert.That(() => new IntelligenceToolImagePart([1], "image/png", " "), Throws.ArgumentException);
        });
    }

    [Test]
    public void AResultOfSeveralPartsKeepsTheirOrderTest()
    {
        IntelligenceToolPart[] parts = [new IntelligenceToolTextPart("Sales by month"), new IntelligenceToolImagePart([1], "image/png", "A chart")];

        var result = IntelligenceToolResult.Succeeded(parts);
        parts[0] = new IntelligenceToolTextPart("changed");

        Assert.That(result.IsSucceeded, Is.True);
        Assert.That(result.Parts.Select(part => part.GetType()), Is.EqualTo(new[] { typeof(IntelligenceToolTextPart), typeof(IntelligenceToolImagePart) }));
        Assert.That(((IntelligenceToolTextPart)result.Parts[0]).Text, Is.EqualTo("Sales by month"));
    }

    [Test]
    public void ACallThatSucceededIsNotMadeWithWordsTest()
    {
        Assert.Multiple(() =>
        {
            Assert.That(() => IntelligenceToolResult.Ended(IntelligenceToolStatus.Succeeded, "fine"), Throws.ArgumentException);
            Assert.That(IntelligenceToolResult.Ended(IntelligenceToolStatus.Refused, "no").IsSucceeded, Is.False);
            Assert.That(IntelligenceToolResult.Ended(IntelligenceToolStatus.Refused, "no").Parts, Is.Empty);
        });
    }

    [Test]
    public void StepsAndDecisionsAreComparedByValueTest()
    {
        Assert.Multiple(() =>
        {
            Assert.That(new IntelligenceToolStep("running", 0.5).Is(new IntelligenceToolStep("running", 0.5)), Is.True);
            Assert.That(new IntelligenceToolStep("running", 0.5).Is(new IntelligenceToolStep("running", null)), Is.False);
            Assert.That(new IntelligenceToolStep("running").Clone().Is(new IntelligenceToolStep("running")), Is.True);
            Assert.That(IntelligenceToolDecision.Deny("no").Is(IntelligenceToolDecision.Deny("no")), Is.True);
            Assert.That(IntelligenceToolDecision.Deny("no").Is(IntelligenceToolDecision.RequireApproval("no")), Is.False);
            Assert.That(IntelligenceToolDecision.ALLOW.Clone().Is(IntelligenceToolDecision.ALLOW), Is.True);
        });
    }

    [Test]
    public void CallsSchemasAndCatalogsAreComparedByValueAndCopiedTest()
    {
        using var arguments = JsonDocument.Parse("""{ "spec": "a.json" }""");
        var call = new IntelligenceToolInvocation("run", arguments.RootElement) { Origin = "test", SessionId = "s1", Caller = "an agent" };
        var schema = new IntelligenceToolSchema("""{ "type": "object" }""");
        var registry = new IntelligenceToolRegistry();
        var contribution = new IntelligenceToolContribution(new IntelligenceToolDefinition { Name = "run" },
            new IntelligenceToolHandlerJson((_, _) => Task.FromResult(JsonSerializer.SerializeToElement(1))));
        registry.Register(contribution);
        var catalog = registry.Snapshot();

        Assert.Multiple(() =>
        {
            Assert.That(call.Clone().Is(call), Is.True);
            Assert.That(new IntelligenceToolInvocation("run", default) { InvocationId = call.InvocationId, Origin = "test", SessionId = "s1", Caller = "an agent" }.Is(call), Is.False);
            Assert.That(call.Clone().Caller, Is.EqualTo("an agent"));
            Assert.That(new IntelligenceToolInvocation("run", arguments.RootElement) { InvocationId = call.InvocationId, Origin = "test", SessionId = "s1" }.Is(call), Is.False, "who calls is a part of the call");
            Assert.That(schema.Clone().Is(schema), Is.True);
            Assert.That(new IntelligenceToolSchema("""{ "type": "object", "properties": { } }""").Is(schema), Is.False);
            Assert.That(contribution.Clone().Is(contribution), Is.True);
            Assert.That(catalog.Clone().Is(catalog), Is.True);
            Assert.That(catalog.Tools[0].Clone().Is(catalog.Tools[0]), Is.True);
        });
    }

    #endregion
}
