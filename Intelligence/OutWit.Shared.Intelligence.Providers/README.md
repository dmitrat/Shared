# OutWit.Shared.Intelligence.Providers

Vendor-neutral contract for language-model providers in OutWit hosts. A caller owns its prompts, its answer schema
and the validation of answers; a provider only sends one structured request and reports the answer, or a failure
that carries no vendor text and no credential.

## The pieces

| Type | What |
|---|---|
| `IIntelligenceProvider` | `SendAsync(IntelligenceRequest)` returns an `IntelligenceResponse`: the text (when the model gave one text part), why it stopped, the model and the tokens |
| `IntelligenceRequest` | the instructions, the content, the answer's JSON schema, the output limit, a model; and (1.1.0) how much the model may think (`IntelligenceReasoning`: `Default`, `None`, `Low`, `Medium`, `High`), a temperature and a seed, each sent where the service takes it |
| `IIntelligenceProviderFactory` | makes a provider over an `IntelligenceConnection` (base URL, default model, retries, timeout) and an `IIntelligenceKeySource`; cheap, so a host may make one per request |
| `IIntelligenceKeySource` | where a provider reads its key, once a request: the operating system's credential store on a desktop, the key a job brought on a server, none for a local server |
| `IIntelligenceProviderPlugin` | the plugin marker (`IWitPlugin` with a `Key`); its `Initialize` registers the vendor's factory |
| `IntelligenceTransportException` | no answer: `NotConfigured`, `AccessDenied`, `Rejected`, `Throttled`, `Unavailable`, `Network`, `Timeout`, with the HTTP status when there was one; and (3.3.0) `RetryAfter`, when the service said how long to wait, `IsContextFull`, when the conversation is longer than the model takes, and `IsModelMissing`, when the service does not have the model; (3.4.0) `ServiceCode` and `ServiceParameter`, the words of the service's protocol for its refusal, never its message |
| `IntelligenceEnvelopeException` | an answer whose envelope could not be read |

## Namespaces (3.0.0)

The types live by kind, as in OutWit.Common: `OutWit.Shared.Intelligence.Providers` holds the implementations
(`IntelligenceStreamAssembler`, `IntelligenceKeySourceFixed`); `.Interfaces` the contracts (`IIntelligenceProvider`,
`IIntelligenceConversationProvider`, `IIntelligenceStreamingProvider`, `IIntelligenceProviderFactory`,
`IIntelligenceProviderPlugin`, `IIntelligenceKeySource`); `.Model` the data and its enumerations (requests, responses,
messages and their parts, capabilities, usage, stream events); `.Exceptions` the three failures; `.Utils` the
conversation check and the model id rule.

Every public type and the namespace it lives in, for a consumer moving from an earlier version:
[MIGRATION.md](https://github.com/dmitrat/Shared/blob/main/Intelligence/MIGRATION.md).

## Why a factory per connection

Email and storage hosts pick one provider by configuration and the provider reads its own key. A model host differs:
a user picks a vendor for each run, and a server may serve many users' keys at once. So every loaded plugin registers
its factory, the host keeps them all and picks one by `ProviderKey`, and the key reaches the provider only through the
key source, once a request.

```csharp
using OutWit.Shared.Intelligence.Providers;
using OutWit.Shared.Intelligence.Providers.Interfaces;
using OutWit.Shared.Intelligence.Providers.Model;

var loader = new WitPluginLoader<IIntelligenceProviderPlugin>(Path.Combine(AppContext.BaseDirectory, "@Intelligence"));
// ... each plugin's Initialize(services) registers an IIntelligenceProviderFactory

var factory = services.GetServices<IIntelligenceProviderFactory>().Single(item => item.ProviderKey == "anthropic");
var provider = factory.Create(new IntelligenceConnection { ModelId = "claude-sonnet-5-5" }, new IntelligenceKeySourceFixed(key));
var answer = await provider.SendAsync(new IntelligenceRequest
{
    Label = "planning", Instructions = "...", Content = "...", Schema = "{...}", MaximumOutputTokens = 2000
});
```

## Providers

- `OutWit.Shared.Intelligence.Provider.Anthropic`: Claude, through the official Anthropic SDK.
- `OutWit.Shared.Intelligence.Provider.OpenAI`: any OpenAI-compatible Chat Completions service: OpenAI, and the
  servers people run themselves (LM Studio, vLLM, llama.cpp).
- `OutWit.Shared.Intelligence.Provider.Ollama` (3.3.0): Ollama over its own API, with the context its models are loaded
  with, and the states of a server of one's own.

## Conversations, tools and streams (1.2.0)

`SendAsync` stays as it was. A provider that can hold a conversation also implements, on the same object:

| Type | What |
|---|---|
| `IIntelligenceConversationProvider` | `ConverseAsync(IntelligenceConversationRequest)`: messages in turn, tools the model may call; its `Capabilities` say what the endpoint is known to do |
| `IIntelligenceStreamingProvider` | `StreamAsync`: the same answer told as it comes, ended by exactly one `Completed` (with the response) or one `Failed` |
| `IntelligenceMessage` | who speaks (`User`, `Assistant`, `Tool`) and what, in parts: `IntelligenceTextPart`, `IntelligenceImagePart` (bytes the host holds; no link is ever fetched; its `Description` (3.3.0) is for a model that does not see, and no provider sends it), `IntelligenceToolCallPart`, `IntelligenceToolResultPart`; an assistant's message may carry what its provider needs back (Claude's thinking with tool uses), opaque and bound to that provider; a text part with `IsContext` (3.3.0) is the application's state said beside a person's words, sent as any text; the message's `Text` is all of it, and `Words` (3.3.0) is what the person said |
| `IntelligenceToolDeclaration` / `IntelligenceToolChoice` | the tools a model is told of (one with `IsDeferred` (3.3.0) only once it looked for it, below), and whether and which it may or must call (a choice cannot be changed once made: `AUTO`, `NONE` and `REQUIRED` are shared) |
| `IntelligenceConversationResponse` | the model's message, why it stopped (`ToolCalls` is not a final answer), the model, the tokens (`IntelligenceUsage`: a count not given is null; `InputTokens` counts every input token, those read from or written to the service's cache included, the same for every provider, `CachedInputTokens` is the part of them read from the cache, and `CacheWriteInputTokens` (3.4.0) the part written to it, which some services charge above plain input); `IsContinuationDropped` (3.3.0) says the service would not take back some of what the history carried for it and answered without |
| `IntelligenceCapabilities` | each capability `Supported`, `Unsupported` or `Unknown`, and where that is known from; a vendor's or a model's name proves nothing |
| `IntelligenceConversationCheck` | the rules every provider holds a request to before sending it: the conversation begins with a person's message and ends with a person's message or the tools' answers (never the model's: a prefill not every model takes); each tool answer answers a call of the message before, every call is answered, nobody says what is not theirs; a tool's name is 1 to 64 of letters, digits, `_` and `-`, as every vendor takes it; an answer's schema is a JSON object |
| `IntelligenceStreamAssembler` | builds a stream's events and its response; a tool call is whole only when its arguments parse as an object, and one cut off is never handed on. `Break` ends the text being gathered, so a provider can keep apart what stood between two texts (Claude's thinking); `CallNamed` names a call whose name came after its id (3.1.0); `CallBroken` ends one the service cut off, which without its first argument would look like a call without arguments (3.4.0) |

## A conversation that is kept (3.3.0)

`IntelligenceMessageJson.Write` and `Read` turn messages into text and back, for a host's own store. **The format is a
promise:** a text written by any version is read by every later one.

- The text names its format's version (`"format": 1`). A later format is refused with a `FormatException` that says so,
  as is a text that is no conversation; nothing is guessed.
- A part a version does not know (or whose image is gone) does not stop the reading: it becomes an
  `IntelligenceUnreadPart`, is written back as it was, and is an ordinary part again for a version that knows it. No
  provider is sent one; the agent says in its place that it could not be read.
- What a provider needs back (`Continuation`) is kept character for character, and sent only to the provider it came
  from: a conversation may go on with another model or vendor.
- Images are in the text as base64, or, with an `IIntelligenceAttachments`, wherever the host keeps them: it is given
  the bytes and answers with a key.

```csharp
var text = IntelligenceMessageJson.Write(messages, images);   // images: the host's IIntelligenceAttachments, or null
var messages = IntelligenceMessageJson.Read(text, images);
```

The text holds the conversation as it was, the application's state with it: keep it where such data may be kept.
A summary of earlier messages is a message too: `IntelligenceMessage.SummaryTo` names the last one it sums up, which stay
where they are (`OutWit.Shared.Intelligence.Agent` makes such summaries and reads them).

`IntelligenceConversationCheck.HistoryProblem` says what is wrong with a kept history before anything is sent.

## The models of a service (3.3.0)

A provider that can say which models its service has implements `IIntelligenceModelCatalog` on the same object.
`ListAsync` gives an `IntelligenceModelList`: the models (`IntelligenceModelInfo`: id, name, context, output limit,
capabilities, size, whether it is loaded, whether the server passes it on to another service; what the service does not say is null or `Unknown`), or why there are none
(`Error` with the status, or `IsUnreadable`). A failure is a result and not an exception, since it is what a settings
page shows; it costs no tokens, so it is also the check of a connection, and needs no model chosen. `FindAsync` gives one, and without a name the connection's.

`IntelligenceDescriptor.IsHosted` says whether what is sent leaves this machine and its network (`IntelligenceAddress`
reads it from the base URL: a private or link-local address, a name without dots, `.local`, `.internal`, `.home.arpa` and the like
stay). When in doubt it is true. It reads the address as written and resolves no name.

## A server that loads its models itself (3.3.0)

`IntelligenceConnection.ContextTokens` and `KeepLoaded` say with how much context such a server loads the model and how
long it keeps it; services whose models are always there are not told. `IntelligenceModelInfo.GivenContextTokens` says how
much of a model's context a request over the connection gets. A stream may begin with `ModelLoading`
(`IntelligenceStreamEventKind`): the answer comes once the model is loaded, which may take minutes.

## A summary made by the service (3.3.0)

`IntelligenceConversationRequest.IsCompaction` asks for a summary of the messages instead of an answer, with the words of
`CompactionInstructions` where the host has its own. Its text is the response's text, and what the service wants back in
the messages' place is its `Continuation`: a message with both and `SummaryTo` set, first in a later request, stands for
what it sums up, and is sent as text to a service that did not make it. Only an endpoint with
`IntelligenceCapability.Compaction` takes such a request; the others refuse it before anything is sent.

## Tools a model looks for first (3.3.0)

`IntelligenceToolDeclaration.IsDeferred` marks a tool the model is told of only once it searched for it, for an endpoint
that searches itself (`IntelligenceCapability.DeferredTools`). The others tell it at once, like any other tool.

## What a provider does not do

A provider carries the conversation and nothing else: it runs no tool, keeps no history and decides nothing. A request that
asks what the endpoint cannot do (an image in a tool's answer to OpenAI-compatible servers, a final schema with tools) is
refused before anything is sent (`IntelligenceCapabilityException`).
