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
   the handler. A call that needs a person's approval waits for the host's `IIntelligenceApprovalBroker` and runs only
   with the approval of that very proposal; without a broker it does not run.
4. Their answers go back, cut to the budget, and the model is asked again, until it answers.

A turn ends with exactly one `TurnCompleted`, `TurnCancelled` or `TurnFailed`, saying why. Budgets
(`IntelligenceAgentBudget`): model requests (8), tool calls (16), runs of one call with the same arguments (2), time
(120 s), output tokens per request, characters of a tool's answer and of the state. A round of nothing but repeated
calls ends the turn. Cancellation starts no new call. One turn runs at a time.

The history a turn leaves is always well formed: a call the turn did not run is answered as not run, and a call id a
server used twice is made unique. A session keeps its history in memory only and gives it up when closed.

```csharp
var runtime = new IntelligenceAgentRuntime(registry, dispatcher, logger);
await using var session = runtime.OpenSession(new IntelligenceAgentSessionOptions
{
    Provider = claude, Instructions = "You help the user operate this application.", Context = [routes, selection]
});
await foreach (var item in session.RunTurnAsync(new IntelligenceUserTurn("Show me the runs that failed today"), ct))
    Show(item);
```
