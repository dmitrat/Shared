# OutWit.Shared.Intelligence.Tools

Application tools for language models and agents, independent of any model vendor, protocol or user interface. A tool
is defined once by the module that owns it and offered to every front alike: an agent embedded in the application, an
MCP server for an external agent, a test. Every call goes through one dispatcher, so every front gets the same
validation, the same policy and the same kinds of answer.

## The pieces

| Type | What |
|---|---|
| `IntelligenceToolDefinition` | what a tool is: its owner, name (1-64 of letters, digits, `_`, `-`), version, title, description, the canonical JSON schema of its arguments (and of its answer, when declared), and what a call does: `Effect`, `DataClass`, `Affinity`, `Replay` |
| `IIntelligenceToolHandler` | what runs it; `IntelligenceToolHandlerJson` for the common shape, a function from the arguments to a JSON answer |
| `IntelligenceToolContribution` | a definition and its handler, as an owner registers them |
| `IIntelligenceToolRegistry` / `IntelligenceToolRegistry` | the tools, in the order they came, one to a name: a second tool of a name is refused (`IntelligenceToolCollisionException`) and never stands in for the first; `Register` returns a lease that retires the tool; `Snapshot` gives a catalog that never changes, with a revision |
| `IntelligenceToolSchema` | the gate: a call's arguments held to the schema before anything runs, refused in words that say which argument and why |
| `IIntelligenceToolPolicy` | the host's decision about each call: `Allow`, `Deny` or `RequireApproval` (`IntelligenceToolPolicyAllowAll` allows all) |
| `IIntelligenceToolDispatcher` / `IntelligenceToolDispatcher` | the one way a call reaches a tool: resolve, validate, decide, run, hold a declared answer to its schema |
| `IntelligenceToolInvocation` | one call: what the caller sent (name, arguments, call id: untrusted) apart from what the host knows (origin, session, principal, progress: trusted) |
| `IntelligenceToolResult` | how the call ended (`Succeeded`, `Refused`, `InvalidArguments`, `NotAvailable`, `StaleContext`, `ApprovalRequired`, `Cancelled`, `Failed`, `OutcomeUnknown`), the answer's parts, a safe code and words |
| `IntelligenceToolStep` | how far a long call has come: what it is at, and the share done where known |

## The schema it holds

A documented subset of JSON Schema, enforced whole, at any depth: `type` (a name or a list), `properties`, `required`,
`additionalProperties` (true, false or a schema), `enum`, `const`, `minimum`, `maximum`, `exclusiveMinimum`,
`exclusiveMaximum`, `minLength`, `maxLength`, `pattern`, `items`, `minItems`, `maxItems`. `description`, `title`,
`default`, `examples` and `format` describe and are read by no one. Any other keyword (`oneOf`, `$ref`, ...) is refused
when the tool is registered: a schema never promises a check that is not made.

Two rules differ from JSON Schema's defaults, on purpose:
- an argument sent as `null` is an argument not sent;
- a tool takes no argument its schema does not name, unless `additionalProperties` says otherwise. An object member
  without `properties` is free-form.

A call's arguments are refused as well when they are longer than 1,000,000 characters, nest deeper than 32 levels, or
give one member twice.

## A tool and a call

```csharp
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
`OperationCanceledException`.

## What it does not do

It runs no model, speaks no protocol and draws no user interface: those are the providers, an MCP adapter and the
host's. It does not sandbox a handler: an installed module is trusted code. A tool's declared effect, data class and
affinity are declarations for the host's policy and dispatcher to act on, not permissions.
