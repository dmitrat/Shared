using System.Text.Json;
using OutWit.Shared.Intelligence.Agent.Interfaces;
using OutWit.Shared.Intelligence.Agent.Model;
using OutWit.Shared.Intelligence.Agent.Tests.Fakes;
using OutWit.Shared.Intelligence.Providers.Model;
using OutWit.Shared.Intelligence.Tools;
using OutWit.Shared.Intelligence.Tools.Interfaces;
using OutWit.Shared.Intelligence.Tools.Model;

namespace OutWit.Shared.Intelligence.Agent.Tests;

/// <summary>
/// What every agent test starts from: a registry with a weather tool that records each run, a session opened over a
/// scripted model, and the ways to read a turn's events and the request a next turn would send.
/// </summary>
public abstract class IntelligenceAgentTestsBase
{
    #region Setup

    [SetUp]
    public void Setup()
    {
        Registry = new IntelligenceToolRegistry();
        Ran = [];
        Register("weather", arguments => $$"""{ "city": "{{arguments.GetProperty("city").GetString()}}", "celsius": 21 }""");
    }

    #endregion

    #region Tools

    private protected IIntelligenceAgentSession Open(ScriptedProvider model, IIntelligenceToolPolicy? policy = null, IIntelligenceApprovalBroker? broker = null,
        IntelligenceAgentBudget? budget = null, IReadOnlyList<IIntelligenceContextProvider>? context = null, bool streamed = true,
        Func<IntelligenceToolCatalogEntry, bool>? offers = null)
    {
        return Runtime(policy).OpenSession(new IntelligenceAgentSessionOptions
        {
            Provider = model, Instructions = "You operate a weather application.", Budget = budget ?? new IntelligenceAgentBudget(),
            Approvals = broker, Context = context ?? [], IsStreamed = streamed, Offers = offers
        });
    }

    private protected IntelligenceAgentRuntime Runtime(IIntelligenceToolPolicy? policy = null)
    {
        return new IntelligenceAgentRuntime(Registry, new IntelligenceToolDispatcher(Registry, policy));
    }

    private protected void Register(string name, Func<JsonElement, string> answer)
    {
        Registry.Register(new IntelligenceToolContribution(
            new IntelligenceToolDefinition { Owner = "test", Name = name, Description = $"The {name}.", InputSchema = """{ "type": "object", "additionalProperties": true }""" },
            new IntelligenceToolHandlerJson((arguments, _) =>
            {
                Ran.Add(name);
                using var document = JsonDocument.Parse(answer(arguments));
                return Task.FromResult(document.RootElement.Clone());
            })));
    }

    private protected static async Task<List<IntelligenceAgentEvent>> RunAsync(IIntelligenceAgentSession session, string text, CancellationToken cancellationToken = default)
    {
        var events = new List<IntelligenceAgentEvent>();
        await foreach (var item in session.RunTurnAsync(new IntelligenceUserTurn(text), cancellationToken))
            events.Add(item);

        return events;
    }

    private protected static IntelligenceAgentEventKind[] Kinds(List<IntelligenceAgentEvent> events)
    {
        return events.Select(item => item.Kind).ToArray();
    }

    // The request a next turn would send, to hold the history to the rules.
    private protected static IntelligenceConversationRequest Next(IIntelligenceAgentSession session)
    {
        return new IntelligenceConversationRequest { Messages = session.Transcript.Append(IntelligenceMessage.User("next")).ToList(), MaximumOutputTokens = 100 };
    }

    #endregion

    #region Properties

    private protected IntelligenceToolRegistry Registry { get; private set; } = null!;

    private protected List<string> Ran { get; private set; } = null!;

    #endregion
}
