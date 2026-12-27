using System.Text.Json;
using OutWit.Shared.Intelligence.Agent.Interfaces;
using OutWit.Shared.Intelligence.Agent.Model;
using OutWit.Shared.Intelligence.Agent.Tests.Fakes;
using OutWit.Shared.Intelligence.Providers.Model;
using OutWit.Shared.Intelligence.Tools;
using OutWit.Shared.Intelligence.Tools.Model;

namespace OutWit.Shared.Intelligence.Agent.Tests;

/// <summary>
/// An application of many tools: the model is not told of a deferred one until it looks for it, by the session's own search
/// or by its service's, and the tools it was told of before never change their place.
/// </summary>
[TestFixture]
public sealed class IntelligenceAgentManyToolsTests : IntelligenceAgentTestsBase
{
    #region Setup

    [SetUp]
    public void Many()
    {
        Defer("events_select_next", "Selects the next event in the filtered list.", "events");
        Defer("events_list", "Lists the events of a day.", "events");
        Defer("report_create", "Writes a report of the day as a file.", "reports");
        Defer("theme_set", "Changes the colours of the window.", "");
    }

    #endregion

    #region Search Tests

    [Test]
    public async Task ADeferredToolIsToldOnlyOnceItIsFoundTest()
    {
        var model = new ScriptedProvider().ThenCall("tools_find", """{"words":"go to the next event"}""").ThenCall("events_select_next", "{}").ThenSay("Done.").ThenSay("Fine.");
        await using var session = Open(model);

        var events = await RunAsync(session, "Next event, please");
        await RunAsync(session, "Thanks");

        Assert.Multiple(() =>
        {
            Assert.That(Told(model.Requests[0]), Is.EqualTo(new[] { "tools_find", "weather" }));
            Assert.That(model.Requests[0].Tools[0].Description, Does.StartWith("This application has 4 more tools than are listed here, for: events, reports. "));
            Assert.That(model.Requests.All(request => request.Instructions.Contains("call tools_find first")), Is.True, "a small model heeds the instructions more than a tool");
            Assert.That(Told(model.Requests[1]), Is.EqualTo(new[] { "tools_find", "weather", "events_select_next", "events_list" }), "those found come last, and the others keep their place");
            Assert.That(model.Requests[1].Tools.Any(tool => tool.IsDeferred), Is.False, "a service that does not search is told of them plainly");
            Assert.That(model.Requests[1].Tools[2].Description, Is.EqualTo("Selects the next event in the filtered list."));
            Assert.That(Told(model.Requests[3]), Is.EqualTo(Told(model.Requests[1])), "and they stay");
            Assert.That(Ran, Is.EqualTo(new[] { "events_select_next" }));
            Assert.That(events.Where(item => item.ToolName == "tools_find").Select(item => item.Kind),
                Is.EqualTo(new[] { IntelligenceAgentEventKind.ToolProposed, IntelligenceAgentEventKind.ToolStarted, IntelligenceAgentEventKind.ToolCompleted }));
        });
    }

    [TestCase("events", "events_list,events_select_next")]
    [TestCase("Create REPORTS", "report_create")]
    [TestCase("day", "events_list,report_create")]
    [TestCase("colours", "theme_set")]
    [TestCase("next event of the day", "events_select_next,events_list")]
    public async Task TheSearchPutsTheBestFirstTest(string words, string names)
    {
        Assert.That(string.Join(',', Found(await Search(words)).Names), Is.EqualTo(names));
    }

    [Test]
    public async Task ASearchThatFindsNothingSaysWhatThereIsTest()
    {
        var (names, answer) = Found(await Search("погода"));

        Assert.That(names, Is.Empty);
        Assert.That(answer.GetProperty("groups").EnumerateArray().Select(group => group.GetString()), Is.EqualTo(new[] { "events", "reports" }));
    }

    [TestCase(1, 4)]
    [TestCase(6, 9)]
    [TestCase(11, 10)]
    public async Task ASearchGivesAFewAndNamesTheOthersTest(int equals, int found)
    {
        foreach (var name in new[] { "set", "copy", "clear" })
            Defer($"filter_{name}", "Filters.", "filters");
        for (var number = 1; number <= equals; number++)
            Defer($"page_{number}", "Shows what the filters leave.", "pages");

        var (names, answer) = Found(await Search("filters"));

        Assert.That(names.Take(3), Is.EqualTo(new[] { "filter_clear", "filter_copy", "filter_set" }));
        Assert.That(names, Has.Length.EqualTo(found), "equals stay together, up to a number");
        Assert.That(answer.TryGetProperty("others", out var others) ? others.GetArrayLength() : 0, Is.EqualTo(equals + 3 - found), "the rest is told by name");
    }

    [Test]
    public async Task ASearchWithoutWordsIsRefusedTest()
    {
        var model = new ScriptedProvider().ThenCall("tools_find", "{}").ThenSay("Sorry.");
        await using var session = Open(model);

        var events = await RunAsync(session, "Hello");

        Assert.That(events.Single(item => item.Kind == IntelligenceAgentEventKind.ToolCompleted).Result!.Status, Is.EqualTo(IntelligenceToolStatus.InvalidArguments));
    }

    #endregion

    #region Call Tests

    [Test]
    public async Task ADeferredToolCalledByItsRightNameRunsTest()
    {
        var model = new ScriptedProvider().ThenCall("report_create", "{}").ThenSay("Written.");
        await using var session = Open(model);

        await RunAsync(session, "Write the report");

        Assert.That(Ran, Is.EqualTo(new[] { "report_create" }));
        Assert.That(Told(model.Requests[1]), Is.EqualTo(new[] { "tools_find", "weather", "report_create" }));
    }

    [Test]
    public async Task WhatComesAndGoesMeanwhileIsHeededTest()
    {
        var lease = Defer("map_open", "Opens the map.", "maps");
        var model = new ScriptedProvider().ThenCall("tools_find", """{"words":"map"}""").ThenSay("Found.").ThenCall("map_open", "{}").ThenCall("tools_find", """{"words":"map route"}""").ThenSay("Fine.");
        await using var session = Open(model);
        await RunAsync(session, "Is there a map?");
        lease.Dispose();
        Defer("route_plan", "Plans a route.", "maps");

        var events = await RunAsync(session, "Open it");

        var ended = events.Where(item => item.Kind == IntelligenceAgentEventKind.ToolCompleted).Select(item => item.Result!).ToList();
        Assert.That((ended[0].Status, ended[0].Code), Is.EqualTo((IntelligenceToolStatus.NotAvailable, IntelligenceAgentToolCode.NOT_OFFERED)));
        Assert.That(Told(model.Requests[^1]), Is.EqualTo(new[] { "tools_find", "weather", "map_open", "route_plan" }), "the one that went keeps its place");
    }

    [Test]
    public async Task WhatTheHostDoesNotOfferIsNotFoundTest()
    {
        var model = new ScriptedProvider().ThenCall("tools_find", """{"words":"events of the day"}""").ThenCall("report_create", "{}").ThenSay("No.");
        await using var session = Open(model, offers: tool => tool.Name != "report_create");

        var events = await RunAsync(session, "Hello");

        Assert.That(Told(model.Requests[^1]), Does.Not.Contain("report_create"));
        Assert.That(events.Last(item => item.Kind == IntelligenceAgentEventKind.ToolCompleted).Result!.Status, Is.EqualTo(IntelligenceToolStatus.NotAvailable));
        Assert.That(Ran, Is.Empty);
    }

    [Test]
    public async Task TheNameOfTheSearchIsTheSessionsTest()
    {
        Register("tools_find", _ => "{}");

        Assert.That(() => Open(new ScriptedProvider()), Throws.ArgumentException.With.Message.Contains("tools_find"));
        await using var session = Open(Searching());
        Assert.That(session, Is.Not.Null, "where the service searches, the name is the application's");
    }

    #endregion

    #region Restore Tests

    [Test]
    public async Task AKeptConversationHasTheToolsItFoundTest()
    {
        var model = new ScriptedProvider().ThenCall("report_create", "{}").ThenCall("tools_find", """{"words":"next event"}""").ThenSay("Done.").ThenSay("Fine.");
        await using var session = Open(model);
        await RunAsync(session, "The report, then the next event");
        await RunAsync(session, "Thanks");
        var later = new ScriptedProvider().ThenSay("Hello again.");

        await using var restored = Runtime().OpenSession(new IntelligenceAgentSessionOptions { Provider = later, History = session.Transcript });
        await RunAsync(restored, "Are you there?");

        Assert.That(Told(later.Requests[0]), Is.EqualTo(new[] { "tools_find", "weather", "report_create", "events_select_next", "events_list" }).And.EqualTo(Told(model.Requests[^1])));
    }

    #endregion

    #region Service Tests

    [Test]
    public async Task AServiceThatSearchesItselfIsGivenAllOfThemMarkedTest()
    {
        var model = Searching().ThenSay("Hello.").ThenCall("route_plan", "{}").ThenSay("Planned.");
        await using var session = Open(model);
        await RunAsync(session, "Hello");
        Defer("route_plan", "Plans a route.", "maps");
        Register("clock", _ => "{}");

        await RunAsync(session, "Plan a route");

        Assert.Multiple(() =>
        {
            Assert.That(model.Requests[0].Tools.Select(tool => (tool.Name, tool.IsDeferred)),
                Is.EqualTo(new[] { ("events_list", true), ("events_select_next", true), ("report_create", true), ("theme_set", true), ("weather", false) }), "no search of the session's own");
            Assert.That(model.Requests[1].Tools.Skip(5).Select(tool => (tool.Name, tool.IsDeferred)), Is.EqualTo(new[] { ("route_plan", true) }),
                "a deferred one may join a conversation, one told at once may not");
            Assert.That(model.Requests[0].Instructions, Does.Contain("Most of the application's tools are not listed, for: events, reports. When none of yours does what the person asks, search for one first"),
                "the service's search says nothing of what the application has");
            Assert.That(model.Requests[0].Instructions, Does.Contain("Search in the language the tools are named in").And.Not.Contain("tools_find"));
            Assert.That(model.Requests.Select(request => request.Instructions).Distinct().Count(), Is.EqualTo(1), "a tool that joins changes nothing the thinking is held to");
            Assert.That(Ran, Is.EqualTo(new[] { "route_plan" }));
        });
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task WhatIsNotToldTakesNoRoomTest(bool isDeferred)
    {
        Registry.Register(Contribution("long", new string('w', 3600), "", isDeferred));
        var model = Searching().ThenSay("Summed up.").ThenSay("Fine.");
        await using var session = Runtime().OpenSession(new IntelligenceAgentSessionOptions
        {
            Provider = model, Compaction = new IntelligenceAgentCompaction { AtTokens = 1000, KeepTurns = 0 },
            History = [IntelligenceMessage.User(new string('q', 900)), new IntelligenceMessage { Role = IntelligenceRole.Assistant, Parts = [new IntelligenceTextPart("Yes.")] }]
        });

        await RunAsync(session, "Hello");

        Assert.That(model.Requests, Has.Count.EqualTo(isDeferred ? 1 : 2));
    }

    [Test]
    public async Task WithoutDeferredToolsNothingIsAddedTest()
    {
        var model = new ScriptedProvider().ThenSay("Hello.");
        await using var session = Open(model, offers: tool => !tool.Definition.IsDeferred);

        await RunAsync(session, "Hello");

        Assert.That(Told(model.Requests[0]), Is.EqualTo(new[] { "weather" }));
        Assert.That(model.Requests[0].Instructions, Does.Not.Contain("tools_find").And.Not.Contain("not listed"));
    }

    #endregion

    #region Tools

    private IDisposable Defer(string name, string description, string group)
    {
        return Registry.Register(Contribution(name, description, group, isDeferred: true));
    }

    private IntelligenceToolContribution Contribution(string name, string description, string group, bool isDeferred)
    {
        return new IntelligenceToolContribution(
            new IntelligenceToolDefinition { Owner = "test", Name = name, Description = description, Group = group, IsDeferred = isDeferred },
            new IntelligenceToolHandlerJson((_, _) =>
            {
                Ran.Add(name);
                return Task.FromResult(JsonSerializer.SerializeToElement(new { done = true }));
            }));
    }

    private async Task<IntelligenceToolResult> Search(string words)
    {
        var model = new ScriptedProvider().ThenCall("tools_find", JsonSerializer.Serialize(new { words })).ThenSay("Fine.");
        await using var session = Open(model);
        return (await RunAsync(session, "Hello")).Single(item => item.Kind == IntelligenceAgentEventKind.ToolCompleted).Result!;
    }

    private static (string[] Names, JsonElement Answer) Found(IntelligenceToolResult result)
    {
        var answer = ((IntelligenceToolJsonPart)result.Parts[0]).Value;
        return (answer.GetProperty("tools").EnumerateArray().Select(name => name.GetString()!).ToArray(), answer);
    }

    private static ScriptedProvider Searching()
    {
        return new ScriptedProvider { Capabilities = IntelligenceCapabilities.Known((IntelligenceCapability.ToolCalling, IntelligenceCapabilityState.Supported), (IntelligenceCapability.DeferredTools, IntelligenceCapabilityState.Supported)) };
    }

    private static string[] Told(IntelligenceConversationRequest request)
    {
        return request.Tools.Select(tool => tool.Name).ToArray();
    }

    #endregion
}
