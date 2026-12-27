# OutWit.Shared.Intelligence.Tools

Application tools for language models and agents, independent of any model vendor, protocol or user interface. A tool
is defined once by the module that owns it and offered to every front alike: an agent embedded in the application, an
MCP server for an external agent, a test. Every call goes through one dispatcher, so every front gets the same
validation, the same policy and the same kinds of answer.

## The pieces

| Type | What |
|---|---|
| `IntelligenceToolDefinition` | what a tool is: its owner, name (1-64 of letters, digits, `_`, `-`), version, title, description, the canonical JSON schema of its arguments (and of its answer, when declared), what a call does: `Effect`, `DataClass`, `Affinity`, `Replay`, and (3.3.0) how long it may take (`MaximumTime`), what it belongs with (`Group`) and whether a model has to look for it first (`IsDeferred`, for one of many tools: `OutWit.Shared.Intelligence.Agent` says how) |
| `IIntelligenceToolHandler` | what runs it; `IntelligenceToolHandlerJson` for the common shape, a function from the arguments to a JSON answer; `IntelligenceToolHandlerResult` (3.3.0) for an answer of several parts |
| `IntelligenceToolContribution` | a definition and its handler, as an owner registers them |
| `IIntelligenceToolRegistry` / `IntelligenceToolRegistry` | the tools, in the order they came, one to a name: a second tool of a name is refused (`IntelligenceToolCollisionException`) and never stands in for the first; `Register` returns a lease that retires the tool; `Snapshot` gives a catalog that never changes, with a revision (an entry keeps its own copy of the definition and gives out copies); `Changed` (3.3.0) is raised after every registration and retirement |
| `IntelligenceToolSchema` | the gate: a call's arguments held to the schema before anything runs, refused in words that say which argument and why |
| `IIntelligenceToolPolicy` | the host's decision about each call: `Allow`, `Deny` or `RequireApproval` (`IntelligenceToolPolicyAllowAll` allows all) |
| `IIntelligenceToolDispatcher` / `IntelligenceToolDispatcher` | the one way a call reaches a tool: resolve, validate, decide, run, hold a declared answer to its schema. It fails closed: only `Allow` runs a call; a decision it does not know, or none, refuses it, and a fault of the registry or the policy is `Failed` with the code `dispatch-fault` |
| `IntelligenceToolInvocation` | one call: what the caller sent (name, arguments, call id, and since 3.3.0 the name the calling program gives itself, `Caller`: untrusted) apart from what the host knows (origin, session, principal, progress: trusted) |
| `IntelligenceToolResult` | how the call ended (`Succeeded`, `Refused`, `InvalidArguments`, `NotAvailable`, `StaleContext`, `ApprovalRequired`, `Cancelled`, `Failed`, `OutcomeUnknown`), the answer's parts, a safe code and words |
| `IntelligenceToolStep` | how far a long call has come: what it is at, and the share done where known |

## Namespaces (3.0.0)

As in OutWit.Common: `OutWit.Shared.Intelligence.Tools` holds the implementations (`IntelligenceToolRegistry`,
`IntelligenceToolDispatcher`, `IntelligenceToolHandlerJson`, `IntelligenceToolHandlerResult`, `IntelligenceToolPolicyAllowAll`); `.Interfaces` the
contracts; `.Model` the data and its enumerations (definitions, calls, results, decisions, catalogs); `.Exceptions` the
refusal, collision and schema failures; `.Schema` the schema gate; `.Utils` the tool name rule.

## The schema it holds

A documented subset of JSON Schema, enforced whole, at any depth: `type` (a name or a list), `properties`, `required`,
`additionalProperties` (true, false or a schema), `enum`, `const`, `minimum`, `maximum`, `exclusiveMinimum`,
`exclusiveMaximum`, `minLength`, `maxLength`, `pattern`, `items`, `minItems`, `maxItems`. `description`, `title`,
`default`, `examples`, `format`, `$schema` and `$comment` describe and are read by no one. Any other keyword (`oneOf`,
`$ref`, ...), a keyword or a property named twice, and an empty list of types are refused when the tool is registered:
a schema never promises a check that is not made. What the schema says of the arguments as a whole (`type`, `enum`,
`const`) holds too.

As in JSON Schema:
- a number with a zero fraction (`1.0`) is an integer, and a number beyond what a decimal holds is still held to its
  bounds (one beyond a double is refused);
- a length counts Unicode characters: a character outside the basic plane counts once;
- a `pattern` matches anywhere in the string unless it anchors itself.

Unlike JSON Schema's ECMA-262, a `pattern` is a .NET regular expression (culture-invariant, given 100 ms to match):
keep to the syntax both share.

Two rules differ from JSON Schema's defaults, on purpose:
- an argument sent as `null` is an argument not sent, and the policy and the tool never see it: the dispatcher gives
  them the arguments as checked (no member sent as `null`, at any depth; no arguments at all is an empty object, held to
  what the schema says of the whole);
- a tool takes no argument its schema does not name, unless `additionalProperties` says otherwise. An object member
  whose schema names no `properties` and says nothing of `additionalProperties` is free-form; one that says
  `"additionalProperties": false` takes no members at all.

A call's arguments are refused as well when they are longer than 1,000,000 characters, nest deeper than 32 levels, or
give one member twice anywhere, however free-form its place. A declared answer is held to the same bounds, and is that
one JSON value and nothing more: a second JSON part or a text beside it is an answer otherwise than declared.

## A tool and a call

```csharp
using OutWit.Shared.Intelligence.Tools;
using OutWit.Shared.Intelligence.Tools.Model;

var registry = new IntelligenceToolRegistry();
registry.Register(new IntelligenceToolContribution(
    new IntelligenceToolDefinition
    {
        Owner = "events",
        Name = "events_select_next",
        Description = "Select the next event in the current filtered list.",
        InputSchema = """{ "type": "object", "properties": {} }""",
        Effect = IntelligenceToolEffect.Navigate
    },
    new IntelligenceToolHandlerJson((arguments, ct) => events.SelectNextAsync(ct))));

var dispatcher = new IntelligenceToolDispatcher(registry, policy: myPolicy, logger: logger);
var result = await dispatcher.InvokeAsync(new IntelligenceToolInvocation("events_select_next", arguments) { Origin = "agent" }, ct);
if (!result.IsSucceeded)
    Console.WriteLine($"{result.Status}: {result.Message}");
```

A handler refuses a call by throwing `IntelligenceToolRefusedException`: the words go to the caller. Anything else it
throws is a fault: logged by the tool's name and the call's id, and answered as `Failed` with the words the host
chooses (`describeFault`); by default none of the exception's. A call whose own token is cancelled throws
`OperationCanceledException`. A handler's steps reach the caller's progress while the call runs; a step said after the
call ended is dropped. The result the caller gets is a copy, named for its call: a result a handler keeps and gives
again is never changed.

## The time of a call (3.3.0)

- **A tool that takes long** says how long it may: `IntelligenceToolDefinition.MaximumTime`. The dispatcher cancels a call
  that takes longer and answers `TIME_SPENT`: as `Failed` for a tool that only reads, as `OutcomeUnknown` for any other,
  since it is not known how far it came. An agent's turn does not count such a call's time as its own. Without a limit a
  call lasts as long as its caller lets it.
- **A tool that asks a person** says so, whether through the application's own dialog or in any other way, and their time
  counts against no limit:

```csharp
IntelligenceToolHandlerJson.OfCall(async (call, ct) =>
{
    using (call.PersonIsAsked())
        return Answer(await dialog.ShowAsync(ct));
})
```

  Who measures the call is told through `IntelligenceToolInvocation.PersonTime`: an agent sets it; a host that calls tools
  for others may.

## An answer with an image (3.3.0)

A tool may answer with several parts, in the order they are to be read: measurements as JSON, words, a picture.

```csharp
new IntelligenceToolHandlerResult(async (call, ct) => IntelligenceToolResult.Succeeded(
[
    new IntelligenceToolJsonPart(measurements),
    new IntelligenceToolImagePart(png, "image/png", "Sales by month, 2026, in thousands")
]))
```

- The description is required: it is what a model that does not see reads in the image's place, and what a log says of it.
  It tells what is shown, not what to make of it.
- A tool that declares its answer (`OutputSchema`) gives its one JSON value, and may put images beside it.
- The size is chosen before the image is made. A conversation keeps it as it is, since a history is only added to, and
  every later request pays for it: Claude counts about ⌈width/28⌉ × ⌈height/28⌉ tokens.

## What it does not do

It runs no model, speaks no protocol and draws no user interface: those are the providers, the MCP server
(`OutWit.Shared.Intelligence.Mcp`) and the host's. It does not sandbox a handler: an installed module is trusted code. A tool's declared effect, data class and
affinity are declarations for the host's policy and dispatcher to act on, not permissions.
