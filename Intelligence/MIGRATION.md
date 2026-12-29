# Moving to Shared.Intelligence 3.x

What each version brought is in [CHANGELOG.md](CHANGELOG.md).

## From 3.3 to 3.4: OpenAI's own service answers a conversation over its Responses API

Nothing needs to be rewritten. A connection to `api.openai.com` is what changes; a compatible server is asked as before.
What a host may notice:

- `ConverseAsync` and `StreamAsync` go to `POST /responses`. A proxy or a key that allows only `/chat/completions` has to
  allow it too.
- `ImageToolResults` and `StructuredOutputWithTools` are `Supported` for OpenAI's own service. The agent then sends an image a
  tool answered with in that answer, and no longer in a message after it.
- The messages of OpenAI's models carry a `Continuation` (their reasoning, encrypted): a host that stores a history stores it
  with them, as it does Claude's. `IntelligenceMessageJson` does.
- A conversation's `Seed` is not sent to OpenAI's own service, which refuses it there.
- **OpenAI's cache is written to by itself, and that costs a quarter more than plain input.** A host whose conversations are one
  request long turns it off (`IntelligenceConnection.IsPromptCached = false`), as it does for Claude.
- A price worked out from the tokens was too low where a cache was written to: `IntelligenceUsage.CacheWriteInputTokens` is the
  part of `InputTokens` to charge at that price. It is null where the service did not say.
- A stream's `Started` comes when the answer begins, not when the request was accepted, and a refusal before it is thrown.

In the `Mcp` package, a host that reads what its clients are told may notice two things: `OpenWorldHint` is said of every tool
(false for all but `Publish`), and an answer with an image has no `StructuredContent` unless the tool declares an `OutputSchema`.
A bridge ends as before when the program is not open; one that shall wait for it is given an `Absence`.

## From 3.1 to 3.3: conversations are kept, turns say why they ended

There was no 3.2. Nothing needs to be rewritten. One thing a host relied on is different, the history, and has a part of its own
below; everything else is added. What a host may notice:

- **Claude's prompt cache is on.** Conversations ask Claude to keep the tools, the instructions and the messages so far:
  the first request writes them at a quarter more than plain input, the later ones read them at a tenth or less. A host
  whose conversations are one request long turns it off (`IntelligenceConnection.IsPromptCached = false`).
- `IntelligenceAgentEvent.Ending` says why a turn ended. `Text` stays, in English, and its wording is for a log: a host
  that compared it now has the code.
- `IntelligenceConversationStopKind.ContextFull`, `IntelligenceStreamEventKind.ModelLoading`,
  `IntelligenceAgentEventKind.AnswerReplaced` and `.ModelLoading`, and `IntelligenceCapabilitySource.EndpointReported` are
  new members of enumerations a host may switch over. The first is an answer that filled the model's context, `Incomplete`
  before; `AnswerReplaced` comes only with a review, `ModelLoading` only from a server that loads its models itself.
- `IntelligenceToolDefinition.MaximumTime`, `IntelligenceToolInvocation.PersonTime` and `.PersonIsAsked()`,
  `IntelligenceMessage.IsFromHost`, the session's `RunTurnAsync(IntelligenceHostTurn)` and `TryAdd`, and
  `IntelligenceAgentSessionOptions.Questions` are new; nothing changes for a host that sets none of them. New event kinds
  come only with them: `QuestionAsked`, `QuestionAnswered`, `WordsAdded`.
- **An image in a tool's answer reaches the model.** Before, the agent sent an empty text in its place, and a conversation
  taken over with one said to OpenAI's models only that it was not shown. `IntelligenceToolImagePart`,
  `IntelligenceToolHandlerResult`, `IntelligenceImagePart.Description` and four limits of the budget are new.
- **A long conversation can be summed up.** `IntelligenceAgentSessionOptions.Compaction` is null unless a host sets it, and
  then a turn may tell `HistoryCompacting` and `HistoryCompacted`, and its `Messages` may hold a summary
  (`IntelligenceMessage.SummaryTo`): store it like the others, and do not show it as a person's words (`Words` is empty).
  `IntelligenceCapability.Compaction`, `IntelligenceConversationRequest.IsCompaction` and
  `IntelligenceModelInfo.GivenContextTokens` are new.
- **A tool may wait until it is looked for.** `IntelligenceToolDefinition.IsDeferred` and `Group` are new; with no deferred
  tool nothing changes. With one, a session offers a tool of its own, `tools_find`, unless the model's service searches
  itself: the application may offer none of that name.
- **Agents outside the application** have a package of their own, `OutWit.Shared.Intelligence.Mcp`: an MCP server over the
  registry and the dispatcher, and the way into a window that is open. `IIntelligenceToolRegistry.Changed`,
  `IntelligenceToolInvocation.Caller` and `IntelligenceApprovalRequest.Origin` and `.Caller` are new. A registry of a host's own
  goes on compiling and working without the event; the clients of the server are then not told of a list that changed.
- `RunTurnAsync(new("..."))` no longer says which turn it means: name `IntelligenceUserTurn`.
- A null turn is refused by `RunTurnAsync` itself, not by the first event asked of it.
- **Ollama has a provider of its own**, `OutWit.Shared.Intelligence.Provider.Ollama` (key `ollama`). A connection to it
  through the OpenAI-compatible provider goes on working; for a conversation with tools move it: the same address (`/v1` at
  its end is passed over), and `ContextTokens` set.
- **The text of `IntelligenceMessageJson` is a promise.** What a version writes, every later one reads; its tests hold a
  text of the first format that never changes.

The packages work together in any mix that resolves to `Providers` 3.3; the agent needs `Tools` 3.3.

### The history is only added to

3.1 took the application's state out of a turn's words once the turn was over, on purpose, and its README said so.
Claude's latest models refuse that: they hold their thinking to every message before it, so the second turn of a
conversation with a context provider failed on them with HTTP 400. In 3.3 nothing that was sent changes. A host meets
this:

- `IIntelligenceAgentSession.Transcript` holds the application's state where it was said, as a text part with
  `IsContext` set. A host that shows the conversation takes `IntelligenceMessage.Words`, which leaves it out;
  `Text` is still all the text parts.
- The state is told only when a provider's text changed; otherwise the model reads that it has not. A provider whose
  text holds something that always changes (the time, to the second) makes the state new in every turn: leave it out,
  or round it.
- The tools offered are chosen when the session opens. A host that registers tools later opens a new session for them;
  `Offers` is still asked at each call, and a tool it turns away is answered as not available.
- `IntelligenceToolChoice.REQUIRED` and `Specific` now go to the Claude models that take them (Opus 5, Sonnet 5,
  Haiku 5.5, Fable 5 and earlier); the later ones refuse them as before.

## From 2.x to 3.0: the types live by kind

Before 3.0.0 every public type of a package lived in its root namespace (`OutWit.Shared.Intelligence.Providers`,
`OutWit.Shared.Intelligence.Tools`, `OutWit.Shared.Intelligence.Agent`). From 3.0.0 they live by kind, as in
OutWit.Common: `Interfaces`, `Model` (data and its enumerations), `Exceptions`, `Utils` (rules and helpers), and
`Schema` in Tools. The names of the types did not change; a consumer changes its `using` lines, and a plugin built
against an earlier version is rebuilt (the change breaks binary compatibility). The providers, their factories and
their plugins stay in their packages' root namespaces.

Every public type and where it lives in 3.x:

## OutWit.Shared.Intelligence.Providers

| Type | Namespace |
|---|---|
| `IntelligenceKeySourceFixed` | `OutWit.Shared.Intelligence.Providers` |
| `IntelligenceStreamAssembler` | `OutWit.Shared.Intelligence.Providers` |
| `IntelligenceCapabilityException` | `OutWit.Shared.Intelligence.Providers.Exceptions` |
| `IntelligenceEnvelopeException` | `OutWit.Shared.Intelligence.Providers.Exceptions` |
| `IntelligenceTransportException` | `OutWit.Shared.Intelligence.Providers.Exceptions` |
| `IIntelligenceAttachments` | `OutWit.Shared.Intelligence.Providers.Interfaces` |
| `IIntelligenceConversationProvider` | `OutWit.Shared.Intelligence.Providers.Interfaces` |
| `IIntelligenceKeySource` | `OutWit.Shared.Intelligence.Providers.Interfaces` |
| `IIntelligenceModelCatalog` | `OutWit.Shared.Intelligence.Providers.Interfaces` |
| `IIntelligenceProvider` | `OutWit.Shared.Intelligence.Providers.Interfaces` |
| `IIntelligenceProviderFactory` | `OutWit.Shared.Intelligence.Providers.Interfaces` |
| `IIntelligenceProviderPlugin` | `OutWit.Shared.Intelligence.Providers.Interfaces` |
| `IIntelligenceStreamingProvider` | `OutWit.Shared.Intelligence.Providers.Interfaces` |
| `IntelligenceCapabilities` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceCapability` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceCapabilitySource` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceCapabilityState` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceConnection` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceConversationRequest` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceConversationResponse` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceConversationStopKind` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceDescriptor` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceImagePart` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceMessage` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceModelInfo` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceModelList` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligencePart` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceReasoning` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceRequest` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceResponse` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceRole` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceStopKind` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceStreamEvent` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceStreamEventKind` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceTextPart` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceToolCallPart` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceToolChoice` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceToolChoiceKind` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceToolDeclaration` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceToolResultPart` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceTransportErrorCode` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceUnreadPart` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceUsage` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceAddress` | `OutWit.Shared.Intelligence.Providers.Utils` |
| `IntelligenceConversationCheck` | `OutWit.Shared.Intelligence.Providers.Utils` |
| `IntelligenceMessageJson` | `OutWit.Shared.Intelligence.Providers.Utils` |
| `IntelligenceModelId` | `OutWit.Shared.Intelligence.Providers.Utils` |

## OutWit.Shared.Intelligence.Tools

| Type | Namespace |
|---|---|
| `IntelligenceToolDispatcher` | `OutWit.Shared.Intelligence.Tools` |
| `IntelligenceToolHandlerJson` | `OutWit.Shared.Intelligence.Tools` |
| `IntelligenceToolHandlerResult` | `OutWit.Shared.Intelligence.Tools` |
| `IntelligenceToolPolicyAllowAll` | `OutWit.Shared.Intelligence.Tools` |
| `IntelligenceToolRegistry` | `OutWit.Shared.Intelligence.Tools` |
| `IntelligenceToolCollisionException` | `OutWit.Shared.Intelligence.Tools.Exceptions` |
| `IntelligenceToolRefusedException` | `OutWit.Shared.Intelligence.Tools.Exceptions` |
| `IntelligenceToolSchemaException` | `OutWit.Shared.Intelligence.Tools.Exceptions` |
| `IIntelligencePersonTime` | `OutWit.Shared.Intelligence.Tools.Interfaces` |
| `IIntelligenceToolDispatcher` | `OutWit.Shared.Intelligence.Tools.Interfaces` |
| `IIntelligenceToolHandler` | `OutWit.Shared.Intelligence.Tools.Interfaces` |
| `IIntelligenceToolPolicy` | `OutWit.Shared.Intelligence.Tools.Interfaces` |
| `IIntelligenceToolRegistry` | `OutWit.Shared.Intelligence.Tools.Interfaces` |
| `IntelligenceToolAffinity` | `OutWit.Shared.Intelligence.Tools.Model` |
| `IntelligenceToolApproval` | `OutWit.Shared.Intelligence.Tools.Model` |
| `IntelligenceToolCatalog` | `OutWit.Shared.Intelligence.Tools.Model` |
| `IntelligenceToolCatalogEntry` | `OutWit.Shared.Intelligence.Tools.Model` |
| `IntelligenceToolContribution` | `OutWit.Shared.Intelligence.Tools.Model` |
| `IntelligenceToolDataClass` | `OutWit.Shared.Intelligence.Tools.Model` |
| `IntelligenceToolDecision` | `OutWit.Shared.Intelligence.Tools.Model` |
| `IntelligenceToolDecisionKind` | `OutWit.Shared.Intelligence.Tools.Model` |
| `IntelligenceToolDefinition` | `OutWit.Shared.Intelligence.Tools.Model` |
| `IntelligenceToolEffect` | `OutWit.Shared.Intelligence.Tools.Model` |
| `IntelligenceToolImagePart` | `OutWit.Shared.Intelligence.Tools.Model` |
| `IntelligenceToolInvocation` | `OutWit.Shared.Intelligence.Tools.Model` |
| `IntelligenceToolJsonPart` | `OutWit.Shared.Intelligence.Tools.Model` |
| `IntelligenceToolPart` | `OutWit.Shared.Intelligence.Tools.Model` |
| `IntelligenceToolReplay` | `OutWit.Shared.Intelligence.Tools.Model` |
| `IntelligenceToolResult` | `OutWit.Shared.Intelligence.Tools.Model` |
| `IntelligenceToolStatus` | `OutWit.Shared.Intelligence.Tools.Model` |
| `IntelligenceToolStep` | `OutWit.Shared.Intelligence.Tools.Model` |
| `IntelligenceToolTextPart` | `OutWit.Shared.Intelligence.Tools.Model` |
| `IntelligenceToolSchema` | `OutWit.Shared.Intelligence.Tools.Schema` |
| `IntelligenceToolName` | `OutWit.Shared.Intelligence.Tools.Utils` |

## OutWit.Shared.Intelligence.Agent

| Type | Namespace |
|---|---|
| `IntelligenceAgentRuntime` | `OutWit.Shared.Intelligence.Agent` |
| `IntelligenceAgentToolCode` | `OutWit.Shared.Intelligence.Agent` |
| `IIntelligenceAgentRuntime` | `OutWit.Shared.Intelligence.Agent.Interfaces` |
| `IIntelligenceAgentSession` | `OutWit.Shared.Intelligence.Agent.Interfaces` |
| `IIntelligenceAnswerReview` | `OutWit.Shared.Intelligence.Agent.Interfaces` |
| `IIntelligenceApprovalBroker` | `OutWit.Shared.Intelligence.Agent.Interfaces` |
| `IIntelligenceContextProvider` | `OutWit.Shared.Intelligence.Agent.Interfaces` |
| `IIntelligenceQuestionBroker` | `OutWit.Shared.Intelligence.Agent.Interfaces` |
| `IntelligenceAgentBudget` | `OutWit.Shared.Intelligence.Agent.Model` |
| `IntelligenceAgentCompaction` | `OutWit.Shared.Intelligence.Agent.Model` |
| `IntelligenceAgentEvent` | `OutWit.Shared.Intelligence.Agent.Model` |
| `IntelligenceAgentEventKind` | `OutWit.Shared.Intelligence.Agent.Model` |
| `IntelligenceAgentSessionOptions` | `OutWit.Shared.Intelligence.Agent.Model` |
| `IntelligenceAnswer` | `OutWit.Shared.Intelligence.Agent.Model` |
| `IntelligenceAnswerVerdict` | `OutWit.Shared.Intelligence.Agent.Model` |
| `IntelligenceAnswerVerdictKind` | `OutWit.Shared.Intelligence.Agent.Model` |
| `IntelligenceApprovalRequest` | `OutWit.Shared.Intelligence.Agent.Model` |
| `IntelligenceContextSnapshot` | `OutWit.Shared.Intelligence.Agent.Model` |
| `IntelligenceHostTurn` | `OutWit.Shared.Intelligence.Agent.Model` |
| `IntelligenceQuestion` | `OutWit.Shared.Intelligence.Agent.Model` |
| `IntelligenceQuestionKind` | `OutWit.Shared.Intelligence.Agent.Model` |
| `IntelligenceQuestionOption` | `OutWit.Shared.Intelligence.Agent.Model` |
| `IntelligenceTurnCall` | `OutWit.Shared.Intelligence.Agent.Model` |
| `IntelligenceTurnEnding` | `OutWit.Shared.Intelligence.Agent.Model` |
| `IntelligenceTurnRecord` | `OutWit.Shared.Intelligence.Agent.Model` |
| `IntelligenceUserTurn` | `OutWit.Shared.Intelligence.Agent.Model` |
