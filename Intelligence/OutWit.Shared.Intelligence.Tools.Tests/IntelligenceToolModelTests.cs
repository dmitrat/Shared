using System.Text.Json;

namespace OutWit.Shared.Intelligence.Tools.Tests;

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
            Affinity = IntelligenceToolAffinity.Background, Replay = IntelligenceToolReplay.NonIdempotent
        };
        var copy = definition.Clone();

        Assert.Multiple(() =>
        {
            Assert.That(copy.Is(definition), Is.True);
            Assert.That(copy, Is.Not.SameAs(definition));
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

    #endregion
}
