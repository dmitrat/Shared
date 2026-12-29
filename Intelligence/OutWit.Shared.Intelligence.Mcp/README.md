# OutWit.Shared.Intelligence.Mcp

The tools of an OutWit application (`OutWit.Shared.Intelligence.Tools`) for agents outside it, over the
[Model Context Protocol](https://modelcontextprotocol.io) and its official SDK (`ModelContextProtocol.Core`). An agent
outside gets what an assistant inside gets (`OutWit.Shared.Intelligence.Agent`): the same registry, the same dispatcher, the
same policy and the same window that asks a person to approve a call. The package also holds the way into an application that
is already open, with what a person has open in it, and no port for that.

## A server

```csharp
var server = new IntelligenceMcpServer(registry, dispatcher, new IntelligenceMcpServerOptions
{
    Name = "reports",                       // as clients and their settings have it
    Title = "Reports",                      // for people
    Version = "4.2.0",
    Instructions = "The reports of the open workbook. Open one with report_open before asking of it.",
    Principal = user,                       // who the calls are made for, as the host knows them
    Offers = tool => tool.Definition.DataClass != IntelligenceToolDataClass.Restricted,
    Approvals = window                      // the broker of the application's assistant
}, loggers);

await server.RunAsync(new StdioServerTransport("reports", loggers), ct);
```

One server serves any number of clients, each over a transport of its own. It speaks both kinds of the protocol the SDK
does: the revisions with a handshake (to 2025-11-25) and the one without (2026-07-28).

**What a client is told of a tool.** Its name, title, description and schemas, and hints from what the tool declares:

| `Effect` | read only | destructive | open world |
|---|---|---|---|
| `Read` | yes | | no |
| `Navigate`, `Visualize`, `Compute`, `Create` | no | no | no |
| `Modify`, `Delete` | no | yes | no |
| `Publish` | no | yes: what was sent is not taken back | yes |

Open world is said of every tool, since a client takes silence for yes and asks its person about each such call. It goes by the
effect alone: a tool that only reads, but reads from the web, is told as one that stays in the application.

`IdempotentHint` is set for a tool whose `Replay` is `Idempotent`. A hint is for the client; what may run is decided by the
host's policy. Deferred tools (`IsDeferred`) are listed with the others: how many of them its model reads is the client's to
decide. A declared answer (`OutputSchema`) is listed when it is an object, which is what every revision of the protocol takes.

**What a call answers.** The parts of the result in order: JSON as text, words, and an image with its description before it,
for a model that does not see. One JSON object rides as structured content too, unless there is an image beside it: some
clients (Codex, and ChatGPT over it) give their model the structured content alone when there is any, and the image would be
lost. A tool that declares its answer keeps the structured content all the same, since clients refuse a declared answer without
it: a tool that answers with images had better declare none. A call that did not succeed (refused, wrong
arguments, a fault, not approved) is an error result in the words of the result, and the session goes on; a tool that is not
there, or that `Offers` turns away, is an error of the protocol.

**What the policy is told.** `Origin` (`mcp`, or as the options say), `Principal`, a `SessionId` for each client, and `Caller`:
the name the client gives itself. A client may call itself anything, so a `Caller` is good for words and for a log and never
the ground of a permission.

**Progress and cancellation.** A client that sends a progress token is told every step a tool reports, in order. A call its
client cancels is cancelled. When a client leaves, its calls have `Grace` (five seconds) to end before they are cancelled.

**A list that changes.** When tools are registered or retired (`IIntelligenceToolRegistry.Changed`) the clients are told, once
for a run of changes; what changed they read themselves.

**Calls side by side.** An agent outside may make several calls at once, and several agents may be there. An application whose
tools cannot stand that says so in its handlers or in a dispatcher of its own.

## An approval

A call the policy wants approved is put to the application's window through `Approvals`, not to the client: the person sees
what would run in the program it would run in. `IntelligenceApprovalRequest.Origin` and `.Caller` say that an agent outside
asks, and which it says it is: show that name as a claim. The call runs only with an approval of that very proposal, and the
policy decides once more over it. While the person thinks, a client that asked for progress hears of it every 15 seconds, since
many give up on a request that says nothing for a minute; when it does give up, the question is taken away. Without `Approvals`
no such call runs.

## Into the open window

An agent starts a program and speaks with it over its standard input and output. That would be a second program, without what
the person has open. So the agent starts a short process that only carries the words to the window:

```
agent  ──stdio──  reports mcp  ──named pipe──  Reports, open, with its tools
```

In the application, once its window is up:

```csharp
var listener = new IntelligenceMcpListener(server, "Reports", loggers);
_ = listener.RunAsync(closing);      // until the token is cancelled; then every agent is let go
```

And as the first thing its `mcp` command does, before any window or framework is loaded:

```csharp
if (args is ["mcp"])
{
    var ending = await new IntelligenceMcpBridge("Reports").RunAsync(CancellationToken.None);
    if (ending == IntelligenceMcpBridgeEnding.NotRunning)
        Console.Error.WriteLine("Open Reports first.");

    return ending is IntelligenceMcpBridgeEnding.AgentLeft or IntelligenceMcpBridgeEnding.ProgramLeft ? 0 : 1;
}
```

- **Who gets in.** The pipe can be opened by the user who runs the program and by no one else on the computer, and the bridge
  speaks only to a pipe of that user. No port is opened. On Windows a window that runs as an administrator is not reached by an
  agent that does not (`NotAllowed`). Any program of the same user can come in: what it may do is the policy's to say, as for
  every call.
- **Whether anyone gets in** is the person's choice: start the listener when they allow it, cancel the token when they do not.
- **Several windows.** The first one opened is reached; when it closes, another takes over (`IsListening` says which it is). A
  program with several profiles names the profile too: `"Reports (test)"`. The name has to be the same on both ends.
- **Nothing else writes to the standard output** of the short process: the client reads it. Words for people go to the
  standard error.
- **No window open.** The bridge waits three seconds (`Wait`) and ends as `NotRunning` without having read a word, so a program
  that can work without a window may serve the agent itself then. Or it stays: see below.
- An agent that closes its input is still answered what it asked for, as a script does that writes its requests and reads what
  comes.

### A bridge that waits for the window

Many agents start their servers once, when they start themselves. A bridge that ends because no window is open, or because it was
closed, is not started again until the agent is. With an `Absence` the bridge stays for as long as the agent does:

```csharp
var bridge = new IntelligenceMcpBridge("Reports")
{
    Absence = new IntelligenceMcpAbsence
    {
        Server = new IntelligenceMcpServerOptions { Name = "reports", Title = "Reports", Version = "4.2.0", Instructions = INSTRUCTIONS },
        Message = "Open Reports, then ask again.",
        NotAllowedMessage = "Reports runs as an administrator. Open it as usual."
    }
};
await bridge.RunAsync(CancellationToken.None);      // AgentLeft, whenever that is
```

- **While no window is open** the bridge answers by itself: the agent is greeted, finds no tools, and a call is an error result in
  the words of `Message`.
- **When a window opens, or opens again,** the bridge finds it within two seconds (`Retry`), introduces the agent to it and tells the
  agent that the list of tools changed. The agent greets nobody again. The program is told the same `Caller` as ever, with a new
  `SessionId`: what a policy allowed for one session does not outlive the window.
- **Give both ends the same `Server` words.** An agent is told who the server is and what to know of it once: by the window when it
  is open at that moment, by the bridge when it is not.
- **A call that was under way when the window closed** is answered with `InterruptedMessage`: that it may have been carried out.
  The bridge never makes a call twice.
- `NotAllowedMessage` is for a window that this agent cannot reach, as one that runs as an administrator.
- An agent whose client does not heed `tools/list_changed` goes on with the list it read first, which is empty if it came first.

## What it does not do

It offers tools: no resources, prompts or sampling. It serves no HTTP: a server on the web needs an identity for each caller,
which this package does not know. It starts no program for an agent.
