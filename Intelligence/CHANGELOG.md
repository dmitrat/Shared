# Changelog

All packages of `OutWit.Shared.Intelligence` carry one version. What a host has to change is in
[MIGRATION.md](MIGRATION.md); how each thing works is in the README of its package.

## 3.4.0 (2026-12-29)

**Conversations with OpenAI's present models, and an MCP bridge that waits for the window.** Nothing has to be rewritten.

### Fixed

- **An assistant with tools gets an answer from OpenAI's own service.** Its present models refuse tools together with
  reasoning on Chat Completions (HTTP 400), and some of them cannot be asked not to reason. Conversations with
  `api.openai.com` now go over the Responses API; one-shot requests and compatible servers go where they went.
- An effort one of OpenAI's models does not take is asked for once and no longer before every request.
- **An image in a tool's answer reaches the model of an agent outside** (`Mcp`) when there is JSON beside it. Some clients, Codex
  and ChatGPT among them, read the structured content alone when there is any: it is left out beside an image now, and the JSON
  goes as text. A tool that declares its answer (`OutputSchema`) keeps it, as the protocol wants.
- `IntelligenceMcpBridge.RunAsync` says who left first. It could say `ProgramLeft` of an agent whose last word the program closed at,
  and `AgentLeft` of a program that closed while the agent was speaking.
- Agents outside are told of every tool but those that publish that it does not go beyond the application (`OpenWorldHint`). Said
  nothing of, a tool counted as one that does, and their person was asked about every call.

### Added

- OpenAI's own service takes images in a tool's answer, and a schema of the answer beside tools; the model's reasoning goes
  back to it between requests.
- `IntelligenceUsage.CacheWriteInputTokens`: what was written to the service's cache, which costs more than plain input. For
  OpenAI and Claude.
- `IntelligenceTransportException.ServiceCode` and `ServiceParameter`: the code of the service's refusal and the parameter it
  named, also in the log. Its message is still never read.
- `IntelligenceStreamAssembler.CallBroken`, for a provider of one's own.
- **An MCP bridge that stays while the program is closed** (`IntelligenceMcpBridge.Absence`): it answers the agent in the
  application's words, and hands it over to the program when that is opened, or opened again. Agents start their servers once,
  so a program opened after them was not there for them. Off unless a host sets it.

## 3.3.0 (2026-12-27)

**An assistant inside an application.** There was no 3.2. Nothing has to be rewritten. Two packages are new:
`Provider.Ollama` and `Mcp`.

### Fixed

- **A conversation that carries the application's state no longer breaks off with Claude's latest models.** The agent
  took the state out of the history after each turn, and these models refuse a conversation whose beginning changed
  (HTTP 400), so it could end at its second turn. The history is now only added to. Should the beginning differ after
  all, for a conversation taken over under other instructions, the request is asked once more without the earlier
  thinking.
- An image in a tool's answer reaches the model. An empty text went in its place.
- A forced choice of a tool goes to the Claude models that take one. It was refused for every model that thinks.

### A conversation

- **It can be kept and opened again** (`IntelligenceMessageJson`, `IntelligenceAgentSessionOptions.History`), with
  another model too. The text it is kept as is a promise: every later version reads it.
- **A long one is summed up** instead of ending when the model's context is full (`Compaction`; off unless a host sets
  it). Claude sums up itself, other models are asked to in words.
- **It costs less.** Claude is asked to keep what was already sent: that costs a quarter more once, and reading it
  again a tenth or less. `IntelligenceConnection.IsPromptCached = false` turns this off, for conversations of one
  request.
- **A turn says why it ended**, in a code: refused, too long, out of its budget, cancelled, not reached
  (`IntelligenceAgentEvent.Ending`).
- **The host can look at an answer before the turn ends with it**, and take it, replace it or have it asked again
  (`IIntelligenceAnswerReview`).
- **The application can begin a turn** (`IntelligenceHostTurn`), and words can be added while one runs (`TryAdd`).

### Tools

- **The model can ask the person** a question, with choices or without (`IIntelligenceQuestionBroker`).
- **A tool can take long**: it has a limit of its own (`MaximumTime`), and the time a person takes to decide counts
  against no limit.
- **A tool can answer with an image** (`IntelligenceToolImagePart`). A model that sees none reads its description.
- **Many tools**: those marked `IsDeferred` are told to the model once it has looked for them. Claude searches itself,
  for other models the session has a tool that finds them. With 47 tools, two local models made the same right calls
  on a quarter to a half of the input tokens.

### Services

- **`OutWit.Shared.Intelligence.Provider.Ollama`**, new: local models over Ollama's own interface, with the context
  the host asks for, a refusal instead of a silently shortened conversation, and a notice while a model loads.
- **`OutWit.Shared.Intelligence.Mcp`**, new: the application's tools for an agent outside it, in the window that is
  already open, with the same policy and the same approvals.
- **The models of a service** and what each of them can do are listed (`IIntelligenceModelCatalog`).
- Claude's thinking is counted (`IntelligenceUsage.ReasoningTokens`), as OpenAI's was.

### Tried

On .NET 8, 9, 10 and 11; live with Claude Haiku 5.5 and Sonnet 5.6 and with Gemma 4 and Qwen 3 through Ollama. The MCP
server was run between separate processes on Windows, not yet on Linux or macOS.

## 3.1.0 (2026-12-09)

What an outside review of 3.0.0 found in the code, fixed.

- **Agent**: a tool that does not heed cancellation no longer outlives a closed session or overlaps the next call.
  Every proposed call ends in an event before the turn does. A turn the model never answered leaves the history as it
  was. Repeated calls are counted whatever the order of their arguments. A budget that cannot hold is refused when the
  session opens.
- **Tools**: the policy and the handler get the arguments as they were checked, with members sent as null left out. A
  declared answer is exactly one JSON value, within the same bound as the arguments.
- **OpenAI**: a streamed refusal is a refusal, a call's name that comes late is taken, and a `Retry-After` given as a
  date is honoured.
- **Claude and OpenAI**: two calls that came with one id never merge.

## 3.0.0 (2026-12-08)

**Conversations, tools and an agent**, where there was one request with one answer.

- `OutWit.Shared.Intelligence.Tools`, new: tool definitions, a checked subset of JSON Schema, a registry, and one
  dispatcher with the host's policy.
- `OutWit.Shared.Intelligence.Agent`, new: a session that runs turns of model and tool calls within a budget, asks for
  approvals, and tells the model the application's state as data.
- The Claude and OpenAI providers hold conversations with tool calls, whole or streamed.
- **Breaking**: the public types moved into namespaces by kind (`Interfaces`, `Model`, `Exceptions`, `Utils`). Their
  names stayed.
- **Breaking**: `IntelligenceUsage.InputTokens` counts every input token, those read from a cache included.

## Earlier

2.0.0 (2026-12-08) brought .NET 11 and OutWit.Common 2.0 and dropped .NET 6 and 7. 1.x were the first providers: one
request, one answer held to a schema.
