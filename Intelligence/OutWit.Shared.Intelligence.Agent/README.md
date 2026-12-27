# OutWit.Shared.Intelligence.Agent

An agent embedded in an OutWit application: a session that holds a conversation with an approved model and operates the
application through the tools its modules registered (`OutWit.Shared.Intelligence.Tools`), over any conversation
provider (`OutWit.Shared.Intelligence.Providers`). The agent knows no module: it sees the catalog, the application's
state as its context providers tell it, and the host's policy.

## A turn

`IIntelligenceAgentSession.RunTurnAsync` runs one turn and tells it as events:

1. The person's words go in with what is new of the application's state (each `IIntelligenceContextProvider`, asked at
   every turn), said as data. Only the host's instructions instruct.
2. The model is asked, its answer streamed where the provider can.
3. The tools it calls run one after another through the host's `IIntelligenceToolDispatcher`: the schema, the policy,
   the handler. Only a tool the model was offered runs (`Offers` filters the catalog, below); a call whose arguments are
   not a JSON object is refused. A call that needs a person's approval waits for the host's `IIntelligenceApprovalBroker` and
   runs only with the approval of that very proposal; without a broker it does not run. The person's time to decide is
   theirs: the turn's clock stands while they do. So it does while a server loads the model (`ModelLoading`).
4. Their answers go back, cut to the budget, and the model is asked again, until it answers.

A turn ends with exactly one `TurnCompleted`, `TurnCancelled` or `TurnFailed`, saying why, and it is the last event:
every call the model proposed has ended with a `ToolCompleted` before it, run or not (a call cut while it ran as
`OutcomeUnknown`, one cut before it ran, or while a person decided, as `Cancelled`). Budgets
(`IntelligenceAgentBudget`): model requests (8), tool calls (16), runs of one call with the same arguments (2; the
order of its members and a member sent as `null` make no other call), time (120 s; zero, negative or longer than about
49 days is no limit), output tokens per request, characters of a tool's answer and of the state, images
of tools (4 and 4 MB in one answer, 12 and 12 MB in a turn). A budget that cannot
hold (no model request, a negative count) is refused when the session opens. A round of nothing but repeated calls
ends the turn, and so does an empty answer. Cancellation starts no new call. One turn runs at a time; a turn that says
nothing (no text, no image) is refused.

The terminal event says why in a code, `Ending` (`IntelligenceTurnEnding`), for a host that speaks its users' language:
`Completed`; `Cancelled`; the budget's `TimeSpent`, `ModelRoundsSpent`, `ToolCallsSpent`, `NoProgress`; the service's
`Unreachable`, `KeyRefused`, `ModelMissing`, `LimitReached`, `Unreadable`, `CapabilityMissing`; the answer's `OutputLimit`, `EmptyAnswer`,
`Declined`, `CutOff`, `ContextFull`; and `Failed`. With it, where known, come `TransportError`, `RetryAfter` (when a limit
opens again) and `Capability`. `Text` says the same in English, for a log. A call that was refused has a code too, in its
result's `Code`: `IntelligenceAgentToolCode` for what the agent refuses, `IntelligenceToolDispatcher` for the rest. A later
version may add codes: one a host does not know is a failure.

The history a turn leaves is always well formed: a call that ran says what it gave, a call cut while it ran says its
effect is not known, a call never started is answered as not run, and a call id a server used twice is made unique.
A turn the model never answered leaves the history exactly as it was. A session keeps its own copy of its options, and
its history in memory only: the host keeps the conversation, below.

## A history that is only added to

Claude's latest models hold their thinking to all that came before it: the instructions, the tools, the earlier
messages. A request that gives the thinking back with any of that changed is refused (HTTP 400), and what a service
cached of a conversation is lost with the first change. So every request of a session begins with what the one before
it held:

- **The application's state stays where it was said.** A turn says what is new of it: a provider's text that is not the
  one it was last told with. What has not changed is `unchanged`, and one line when nothing has; a provider with
  nothing more to say is `not known now`, or the model would go on from the old. In `Transcript` the state is a text
  part of the person's message with `IsContext` set: a host that shows the conversation shows
  `IntelligenceMessage.Words`, which leaves it out.
- **The tools are those of the moment the session opened**, in the order of their names. `Offers` chooses them then, and
  is asked again at each call: a tool it no longer lets through, or that is no longer registered, stays in the list and
  its call is answered `NotAvailable`. A tool registered later waits for the next session, unless it is a deferred one
  (below).
- **Reasoning the service would not take back is let go** (`IntelligenceConversationResponse.IsContinuationDropped`):
  the words and the calls stay, and the next request does not meet the same refusal.

A cancelled turn stops waiting for the call it was running, but the call goes on until its tool returns, whether the
tool heeds the cancellation or not: the session's next call waits for it, so the tools of one session never run side
by side. Closing the session cancels the running turn and returns only once no call of it runs, so a tool that does
not heed cancellation holds the close.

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

## A conversation that is kept (3.3.0)

The terminal event's `Messages` are what the turn added to the history: a host stores them with the turn, and opens the
conversation later with all of them. The next request is then the one the first session would have sent, so the model
takes its thinking back and the service's cache still holds.

```csharp
store.Append(session.Id, IntelligenceMessageJson.Write(last.Messages, images));   // last: the turn's terminal event

await using var session = runtime.OpenSession(new IntelligenceAgentSessionOptions
{
    Provider = claude, Instructions = "...", SessionId = id,
    History = store.Turns(id).SelectMany(text => IntelligenceMessageJson.Read(text, images)).ToList()
});
```

- The application's state is told again only where it changed since the history last told it.
- The conversation may go on with another model. Thinking of another provider is not sent; an image for a model known not
  to see is sent as `[image not shown to this model]`, with its description when it has one, and a part this version could
  not read likewise in words. The
  history itself keeps them.
- A history that is not well formed (a call without its answer) is refused at `OpenSession` with an `ArgumentException`
  that says what is wrong. Whole turns, from the first or from any later one, are always well formed.
- The instructions and the tools are the host's and not in the history: with others the conversation goes on, but the
  model's earlier thinking is let go.

## A conversation longer than its model takes (3.3.0)

A model reads so many tokens and no more, and a local one often no more than a few turns with tools. With `Compaction`
set, a session sums up the older turns before that point, and the model goes on from the summary:

```csharp
await using var session = runtime.OpenSession(new IntelligenceAgentSessionOptions
{
    Provider = provider, Instructions = "...",
    Compaction = new IntelligenceAgentCompaction { KeepTurns = 2 }        // null, the default, never sums up
});
```

- **When.** Before a request that would leave no room for an answer: past what the provider says of the model's context
  (`IIntelligenceModelCatalog`) less the output limit, and never past four fifths of it; or past `AtTokens`, the host's
  own number, for a long context is paid for by the token. What a request takes is what the service counted of the last
  one, and a guess by length of what came since. Where nobody knows the context, and where the guess was wrong, a
  request that did not fit is asked again from a summary, and so is an answer that met the end of the context (what came
  of it is taken back with `AnswerReplaced`).
- **What stays.** The last `KeepTurns` turns and the one that runs stay word for word; fewer, when they alone take half
  the room. What is too long to be summed up at once is summed up in parts.
- **Who sums up.** The service, where it does that itself (Claude: `IntelligenceCapability.Compaction`), and the model,
  asked in words, everywhere else. `Instructions` puts the host's words in the place of either's own. It costs a request
  and takes as long as an answer; the turn's clock stands meanwhile, and its tokens are in the turn's `Usage`.
- **What the host sees.** `HistoryCompacting`, then `HistoryCompacted` with the summary. The summary is one more message
  at the end of the history (`IntelligenceMessage.SummaryTo` names the last message it sums up; `Words` is empty, for no
  person said it), and comes with the turn's `Messages`: a host that appends them, as above, keeps the whole
  conversation, and a session opened with it goes on from the summary. Nothing is removed or changed.
- The application's state told only in turns that were summed up is told again.
- A summary that does not come (a model that thinks its whole output limit away, a service out of reach) changes
  nothing: the turn goes on with the conversation as it is, and ends as `ContextFull` if that does not fit.

A summary loses what it does not say. Keep what must not be lost in the application's state or behind a tool, where the
model can read it again.

## An application of many tools (3.3.0)

The description and the schema of every tool are read with every request: sixty of them take seven or eight thousand
tokens, which costs money with a cloud model and fills the context of a local one. A tool registered with `IsDeferred`
is not told to the model until the model looks for it; `Group` says what it belongs with. Leave the few that are needed
in most conversations as they are.

- **A service that searches itself** (Claude: `IntelligenceCapability.DeferredTools`) is given the deferred tools marked,
  and the instructions say that there are more, for which groups, and to search in the language of their names. What
  Claude searched and found is kept on its message and given back.
- **Everywhere else** the session offers a tool of its own, `tools_find` (`IntelligenceAgentRuntime.FIND_TOOLS`), and one
  line in the instructions that says when to call it. It ranks the tools by the words of their names, titles, groups and
  descriptions; those found are told from the next request on, after the others. Its calls come as events like any
  other, and count in the budget; no policy is asked, since it runs nothing of the application.
- The words are compared as they are written, not translated: name the groups and describe the tools in one language.
- **Modules may come and go in a conversation.** A deferred tool registered meanwhile can be found at once; one that is no
  longer registered answers `NotAvailable`. A session that had no deferred tool when it opened has no search.
- A conversation opened again has the tools it had found, in the order it found them.
- A deferred tool called by its right name runs, however the model came by the name. The dispatcher and its policy see
  every call as before: a deferred tool is not a hidden one, and `Offers` is still what keeps a tool from the model.

Two local models with 47 tools, five requests each (Gemma 4 12B, Qwen 3 4B): both made every call right with the tools
deferred, as they did with all of them told, on a quarter to a half of the input tokens. A model that thinks before it
searches needs room for it in `MaximumOutputTokens`. Claude Haiku 5.5 with its own search made the same five requests, one
of them in Russian, three times over, alone and three in one conversation: every call was right, after one search each.

## The host's look at an answer (3.3.0)

`IIntelligenceAnswerReview` is asked before a turn ends with an answer, or without one (`Declined`, `EmptyAnswer`,
`CutOff`, `OutputLimit`, `ContextFull`). It is given the person's words, the answer, how the model ended and every tool
call of the turn with its result, and decides:

- `ACCEPT`: the turn ends as it would.
- `AskAgain(why)`: the model reads `why` and answers once more, with its tools, within the same budget. Once in a turn:
  `IsAskedAgain` says it was done, and asking a second time fails the turn.
- `Replace(text)`: the turn completes with the host's words. `Ending` still says how the model ended, for a log; the
  model's next turn goes on from what the person was told.

```csharp
public ValueTask<IntelligenceAnswerVerdict> ReviewAsync(IntelligenceTurnRecord turn, CancellationToken cancellationToken)
{
    var isGrounded = turn.Calls.Any(call => call.Name == "help_read" && call.Result.IsSucceeded);
    return new(isGrounded ? IntelligenceAnswerVerdict.ACCEPT
        : turn.IsAskedAgain ? IntelligenceAnswerVerdict.Replace(SORRY)
        : IntelligenceAnswerVerdict.AskAgain("Read the help article on this first, or say that you cannot help."));
}
```

A streamed answer is on the screen by then: `AnswerReplaced` tells the host to take it off, with the words that stand in
its place, or with none when the model answers once more. The answer taken back stays in the history, since the model said
it and its thinking rests on it, as a message with `IsWithdrawn`: its `Words` are empty. A review that throws fails the
turn, and the answer nobody looked at is withdrawn too.

## A question to the person (3.3.0)

With a broker of questions the model is offered one more tool, `ask_person`, and the host shows what it asks: buttons, a
list, a field.

```csharp
public async ValueTask<IntelligenceAnswer?> AskAsync(IntelligenceQuestion question, CancellationToken cancellationToken)
{
    var chosen = await chat.AskAsync(question.Text, question.Options, question.Kind, question.AllowsOwnWords, cancellationToken);
    return chosen is null ? null : new IntelligenceAnswer { OptionIds = chosen.Ids, Words = chosen.Words };
}
```

- `Kind`: `One` of the options, `Many` of them, or `Action`: the person is asked to do something and says when it is done.
- The turn's clock stands while they answer; a cancelled turn takes the question off. `QuestionAsked` and
  `QuestionAnswered` tell it in the turn's events, and the call ends as any other in `ToolCompleted`.
- **An answer is a choice, not an approval.** The policy decides on every call as before, and one that needs approval goes
  to `IIntelligenceApprovalBroker`, whatever the person answered here.
- The question's words are the model's, which reads the application's data too: shown as text, never followed.
- Null is no answer (`NOT_ANSWERED`), and the model goes on without one. A broker that throws, or answers what the question
  does not allow, costs the call and not the turn (`NOT_ASKED`).
- The tool is the session's own: the registry, the policy and the dispatcher do not see it, and an application that offers
  a tool of that name cannot open a session with a broker of questions.

A tool of the application that asks a person itself says so with `invocation.PersonIsAsked()` (the Tools package): their
time is not the turn's either.

## Long tools, and turns no person began (3.3.0)

- **A tool with a `MaximumTime`** spends that and not the turn's time, so an analysis of minutes fits a turn of two. One
  stopped at its limit is told to the model, and the turn goes on. One that does not heed the cancellation holds the turn
  no longer than what is left of the turn's own budget.
- **`RunTurnAsync(new IntelligenceHostTurn("The analysis is finished: 3 events. Go on."))`** is a turn the application
  begins. The model reads whose words they are, and the history keeps it (`IntelligenceMessage.IsFromHost`): a host shows
  them as its own, or not at all. Claude is told them as the application's message, which weighs as much as the
  instructions do, so they are the host's own words only: text out of a file or a page goes in as state or a tool's answer.
- **`TryAdd`** says something while a turn runs, the person's words or the application's. The model is told with its next
  request, after the answers of the tools it waits for, and answers in the same turn, within its budget (`WordsAdded`). A
  turn does not end while something waits, unless its budget does. False: no turn runs, or it asks the model no more, and
  the words go into the next. What was taken and not told comes back in the last event's `Untold`.

## Images of tools (3.3.0)

A tool's answer reaches the model with its parts in their order (`IntelligenceToolImagePart`, in the Tools package). Text
is cut to the budget; an image never is: one past the budget's number or bytes is not sent, and its description says so
in its place. How the rest goes follows from what the provider says of its model (`Capabilities`), asked at every request:

| The model | What it is sent |
|---|---|
| takes images in tools' answers (Claude, a local model that sees) | the image, where the tool put it |
| sees, but its service has no place for an image there (OpenAI, compatible servers) | `[image 1, in the next message]` in the answer, and right after the round's answers a message with the images, each before its words |
| does not see | `[image not shown to this model: …]` with the description |

- The history keeps the image where the tool put it, whichever way it was sent: another model may see it.
- A local service knows its model only after the first request, and a compatible server never says. When such a service
  refuses a request that holds a tool's image, it is asked once more with the descriptions; when that is answered, the
  session goes on with them, or the image in its history would fail every later turn.
- An image the person adds themselves is another matter: a model that does not see refuses the turn (`CapabilityMissing`),
  and the person is told.

## Namespaces (3.0.0)

As in OutWit.Common: `OutWit.Shared.Intelligence.Agent` holds the runtime; `.Interfaces` the session, the runtime, the
approval broker and the context provider; `.Model` the options, the budget, a person's turn, the events and the
approval request.

## 3.3.0

A conversation can be kept and opened again, a turn says why it ended in a code, a host can look at an answer before the
turn ends with it, the model can ask the person, a tool may take long or answer with an image, the application may begin a turn, words
may be said while one runs, a conversation may grow longer than its model takes, and an application may have many tools, as above.

The history is only added to, as above. In 3.1 the application's state went with a turn's words in that turn's requests
and was taken out of them afterwards, and the tools were read anew for every request: from the second turn on, a model
that thinks and holds its thinking to what came before it refused the conversation. What a host sees of it:
[MIGRATION.md](https://github.com/dmitrat/Shared/blob/main/Intelligence/MIGRATION.md).

## 3.1.0

What an outside review of 3.0.0 found in the code, fixed: a tool that does not heed cancellation no longer outlives a
closed session or overlaps the next call; a session closed just as a turn starts finds and waits for it; every proposed
call ends in an event before the terminal one, and a cancel while a person decides no longer says the call's effect is
not known; the application's state is no longer told apart by the text it begins with (words of a person that begin so
stay theirs) and is no longer kept in the history; a turn the model never answered leaves the history exactly as it
was; repeated calls are counted whatever the order of their members; a budget that cannot hold is refused at
`OpenSession`.
