# OutWit.Shared.Intelligence.Agent

An agent embedded in an OutWit application: a session that holds a conversation with an approved model and operates the
application through the tools its modules registered (`OutWit.Shared.Intelligence.Tools`), over any conversation
provider (`OutWit.Shared.Intelligence.Providers`). The agent knows no module: it sees the catalog, the application's
state as its context providers tell it, and the host's policy.

## A turn

`IIntelligenceAgentSession.RunTurnAsync` runs one turn and tells it as events:

1. The person's words go in with the application's state now (each `IIntelligenceContextProvider`, asked at every turn),
   said as data. Only the host's instructions instruct.
2. The model is asked, its answer streamed where the provider can.
3. The tools it calls run one after another through the host's `IIntelligenceToolDispatcher`: the schema, the policy,
   the handler. Only a tool the model was offered runs (`Offers` filters the catalog); a call whose arguments are not a
   JSON object is refused. A call that needs a person's approval waits for the host's `IIntelligenceApprovalBroker` and
   runs only with the approval of that very proposal; without a broker it does not run. The person's time to decide is
   theirs: the turn's clock stands while they do.
4. Their answers go back, cut to the budget, and the model is asked again, until it answers.

A turn ends with exactly one `TurnCompleted`, `TurnCancelled` or `TurnFailed`, saying why; every call the model
proposed ends with a `ToolCompleted`, run or not. Budgets (`IntelligenceAgentBudget`): model requests (8), tool calls
(16), runs of one call with the same arguments (2), time (120 s; zero, negative or longer than about 49 days is no
limit), output tokens per request, characters of a tool's answer and of the state. A round of nothing but repeated
calls ends the turn, and so does an empty answer. Cancellation starts no new call. One turn runs at a time; a turn
that says nothing (no text, no image) is refused.

The history a turn leaves is always well formed: a call that ran says what it gave, a call cut while it ran says its
effect is not known, a call never started is answered as not run, and a call id a server used twice is made unique.
A turn the model never answered leaves nothing. Only the latest state of the application stays in the history. A
session keeps its own copy of its options and its history in memory only; closing it cancels the running turn, waits
for it to stop and keeps nothing of it.

```csharp
using OutWit.Shared.Intelligence.Agent;
using OutWit.Shared.Intelligence.Agent.Model;

var runtime = new IntelligenceAgentRuntime(registry, dispatcher, logger);
await using var session = runtime.OpenSession(new IntelligenceAgentSessionOptions
{
    Provider = claude, Instructions = "You help the user operate this application.", Context = [routes, selection]
});
await foreach (var item in session.RunTurnAsync(new IntelligenceUserTurn("Show me the runs that failed today"), ct))
    Show(item);
```

## Namespaces (3.0.0)

As in OutWit.Common: `OutWit.Shared.Intelligence.Agent` holds the runtime; `.Interfaces` the session, the runtime, the
approval broker and the context provider; `.Model` the options, the budget, a person's turn, the events and the
approval request.
