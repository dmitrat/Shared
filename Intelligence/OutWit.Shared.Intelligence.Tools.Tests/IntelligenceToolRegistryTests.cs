using System.Text.Json;
using OutWit.Shared.Intelligence.Tools.Exceptions;
using OutWit.Shared.Intelligence.Tools.Interfaces;
using OutWit.Shared.Intelligence.Tools.Model;

namespace OutWit.Shared.Intelligence.Tools.Tests;

/// <summary>
/// The registry: tools in the order they came, one to a name, the second of a name refused and the first left as it
/// was, a catalog that never changes, a revision raised by every registration and retirement, and nothing that cannot
/// be held let in.
/// </summary>
[TestFixture]
public class IntelligenceToolRegistryTests
{
    #region Registration Tests

    [Test]
    public void ToolsAreListedInTheOrderTheyCameTest()
    {
        var registry = new IntelligenceToolRegistry();
        registry.Register(Tool("whoami", "host"));
        registry.Register(Tool("verify_run", "verify"));
        registry.Register(Tool("capacity", "host"));

        var catalog = registry.Snapshot();

        Assert.Multiple(() =>
        {
            Assert.That(catalog.Tools.Select(tool => tool.Definition.Name), Is.EqualTo(new[] { "whoami", "verify_run", "capacity" }));
            Assert.That(catalog.Find("verify_run")!.Definition.Owner, Is.EqualTo("verify"));
            Assert.That(catalog.Find("Verify_Run"), Is.Null, "a name is held to its letters");
            Assert.That(catalog.Find(null), Is.Null);
        });
    }

    [Test]
    public void ASecondToolOfANameIsRefusedAndTheFirstStaysTest()
    {
        var registry = new IntelligenceToolRegistry();
        registry.Register(Tool("status", "host", answer: "first"));

        Assert.That(() => registry.Register(Tool("status", "sweep", answer: "second")),
            Throws.TypeOf<IntelligenceToolCollisionException>()
                .With.Message.EqualTo("the tool 'status' of 'sweep' is refused: 'host' has a tool of that name")
                .And.Property(nameof(IntelligenceToolCollisionException.Holder)).EqualTo("host"));

        var catalog = registry.Snapshot();
        Assert.That(catalog.Tools, Has.Count.EqualTo(1));
        Assert.That(catalog.Find("status")!.Definition.Owner, Is.EqualTo("host"), "no tool stands in for another");
    }

    [Test]
    public void ACatalogNeverChangesAndTheNextHasAHigherRevisionTest()
    {
        var registry = new IntelligenceToolRegistry();
        var before = registry.Snapshot();
        var lease = registry.Register(Tool("whoami", "host"));
        var registered = registry.Snapshot();
        lease.Dispose();
        var retired = registry.Snapshot();

        Assert.Multiple(() =>
        {
            Assert.That(before.Tools, Is.Empty);
            Assert.That(registered.Tools, Has.Count.EqualTo(1));
            Assert.That(retired.Tools, Is.Empty, "the lease retires the tool");
            Assert.That(registered.Revision, Is.GreaterThan(before.Revision));
            Assert.That(retired.Revision, Is.GreaterThan(registered.Revision));
            Assert.That(registry.Snapshot(), Is.SameAs(retired), "an unchanged registry gives the same catalog");
        });

        lease.Dispose();
        Assert.That(registry.Snapshot().Revision, Is.EqualTo(retired.Revision), "a lease retires once");
    }

    [Test]
    public void EveryChangeIsRaisedOnceItIsThereTest()
    {
        var registry = new IntelligenceToolRegistry();
        var seen = new List<int>();
        registry.Changed += (sender, _) => seen.Add(((IIntelligenceToolRegistry)sender!).Snapshot().Tools.Count);

        var lease = registry.Register(Tool("whoami", "host"));
        registry.Register(Tool("capacity", "host"));
        Assert.That(() => registry.Register(Tool("capacity", "sweep")), Throws.TypeOf<IntelligenceToolCollisionException>());
        lease.Dispose();
        lease.Dispose();

        Assert.That(seen, Is.EqualTo(new[] { 1, 2, 1 }), "neither a tool refused nor a lease disposed again changes anything");
    }

    [Test]
    public void ARegistryOfAHostsOwnNeedNotRaiseItTest()
    {
        IIntelligenceToolRegistry registry = new Silent();
        var isRaised = false;
        EventHandler changed = (_, _) => isRaised = true;

        registry.Changed += changed;
        registry.Register(Tool("whoami", "host"));
        registry.Changed -= changed;

        Assert.That(isRaised, Is.False);
    }

    [Test]
    public void ARetiredNameMayBeRegisteredAgainTest()
    {
        var registry = new IntelligenceToolRegistry();
        registry.Register(Tool("whoami", "a")).Dispose();
        registry.Register(Tool("whoami", "b"));

        Assert.That(registry.Snapshot().Find("whoami")!.Definition.Owner, Is.EqualTo("b"));
    }

    [TestCase("")]
    [TestCase("verify run")]
    [TestCase("ünicode")]
    [TestCase("a.b")]
    public void AToolWithoutAToolNameIsRefusedTest(string name)
    {
        Assert.That(() => new IntelligenceToolRegistry().Register(Tool(name, "host")),
            Throws.ArgumentException.With.Message.StartsWith($"'{name}' is not a tool name"));
    }

    [Test]
    public void AToolWhoseSchemaCannotBeHeldNeverReachesTheCatalogTest()
    {
        var registry = new IntelligenceToolRegistry();
        var tool = Tool("odd", "host");
        tool.Definition.InputSchema = """{ "type": "object", "oneOf": [] }""";

        Assert.That(() => registry.Register(tool), Throws.TypeOf<IntelligenceToolSchemaException>());
        Assert.That(registry.Snapshot().Tools, Is.Empty);

        var answer = Tool("odd_answer", "host");
        answer.Definition.OutputSchema = "{ nope";
        Assert.That(() => registry.Register(answer), Throws.TypeOf<IntelligenceToolSchemaException>());
    }

    [Test]
    public void TheDefinitionRegisteredIsACopyTest()
    {
        var definition = new IntelligenceToolDefinition { Owner = "host", Name = "whoami" };
        var registry = new IntelligenceToolRegistry();
        registry.Register(new IntelligenceToolContribution(definition, Answering("x")));
        definition.Name = "renamed";

        Assert.That(registry.Snapshot().Find("whoami"), Is.Not.Null);
    }

    [Test]
    public void WhatTheCatalogHoldsNeverChangesUnderItTest()
    {
        var registry = new IntelligenceToolRegistry();
        var contribution = Tool("whoami", "host");
        registry.Register(contribution);

        contribution.Definition.Name = "renamed";
        registry.Snapshot().Tools[0].Definition.Name = "changed";

        var entry = registry.Snapshot().Find("whoami");
        Assert.That(entry, Is.Not.Null);
        Assert.That((entry!.Name, entry.Definition.Name), Is.EqualTo(("whoami", "whoami")));
    }

    [Test]
    public void ToolsRegisteredAtOnceFromManyThreadsAreAllThereOnceTest()
    {
        var registry = new IntelligenceToolRegistry();
        var collisions = 0;

        Parallel.For(0, 200, index =>
        {
            try
            {
                registry.Register(Tool($"tool_{index % 100}", $"owner{index}"));
            }
            catch (IntelligenceToolCollisionException)
            {
                Interlocked.Increment(ref collisions);
            }
        });

        Assert.Multiple(() =>
        {
            Assert.That(registry.Snapshot().Tools, Has.Count.EqualTo(100));
            Assert.That(collisions, Is.EqualTo(100));
            Assert.That(registry.Snapshot().Revision, Is.EqualTo(100));
        });
    }

    #endregion

    #region Tools

    private static IntelligenceToolContribution Tool(string name, string owner, string answer = "ok")
    {
        return new IntelligenceToolContribution(new IntelligenceToolDefinition { Owner = owner, Name = name, Description = $"The tool {name}." }, Answering(answer));
    }

    private static IIntelligenceToolHandler Answering(string answer)
    {
        return new IntelligenceToolHandlerJson((_, _) => Task.FromResult(JsonSerializer.SerializeToElement(answer)));
    }

    #endregion

    #region Nested

    // As a registry written before the event was there.
    private sealed class Silent : IIntelligenceToolRegistry
    {
        private readonly IntelligenceToolRegistry m_registry = new();

        public IDisposable Register(IntelligenceToolContribution contribution) => m_registry.Register(contribution);

        public IntelligenceToolCatalog Snapshot() => m_registry.Snapshot();
    }

    #endregion
}
