# OutWit.Shared.Intelligence.Provider.OpenAI

OpenAI's own service, and any server that copies its Chat Completions protocol, for OutWit hosts, behind the
vendor-neutral contract of `OutWit.Shared.Intelligence.Providers`. Conversations go to OpenAI's own service over its
Responses API (3.4.0); everything else goes over Chat Completions. Plain HTTP, no vendor SDK.

| Service | Base URL | Key |
|---|---|---|
| OpenAI | default (`https://api.openai.com/v1`) | required |
| Ollama | `http://host:11434/v1` (for a conversation with tools: `Provider.Ollama`) | none |
| LM Studio | `http://host:1234/v1` | none |
| vLLM, llama.cpp server | `http://host:port/v1` | as the server is set up |

- **Structured answers:** a request's JSON schema becomes `response_format: json_schema`, without `strict`: the
  schema is the service's best effort, and the caller checks the answer against it.
- **The output limit** goes as `max_completion_tokens` to OpenAI's own service (its newer models refuse `max_tokens`)
  and as `max_tokens` to every other server.
- **Thinking, temperature and seed (1.1.0):** a request's `Reasoning` goes as `reasoning_effort` (`none`, `low`,
  `medium`, `high`; nothing for `Default`), which Ollama and LM Studio honour too (`none` turns a model's thinking
  off; Ollama ignores its own `think` field on this endpoint); `Temperature` and `Seed` go as `temperature` and
  `seed` when set. A model that thinks to the output limit stops with `OutputLimit` and no answer: the same request
  with `Reasoning = None` is the usual way on.
- **The least thinking a model takes (1.1.1):** OpenAI's own models differ in it (gpt-5.1 and later `none`, gpt-5
  `minimal`, the o-series `low`), so a request with `Reasoning = None` that OpenAI's own service refuses (HTTP 400) is
  asked again with `minimal`, then `low`, then with no effort named (a model that does not think takes none); a
  refusal of all four is the refusal. Any HTTP 400 moves to the next step. Other servers get `none` once. This is
  `SendAsync`; a conversation (below) moves on only when the service refused the effort itself.
- **Retries** of 408, 409, 429, 5xx and dropped connections, as many as the connection allows, waiting what the
  service's `Retry-After` asks (at most 30 s) or 0.5 s doubling to 8 s. A refused request (other 4xx) and a timeout
  are not retried.
- **Nothing leaks:** a failure carries a category, the HTTP status and (3.4.0) the error's `code` and `param`
  (`ServiceCode`, `ServiceParameter`), never the service's body or its message, which can repeat the request; what does
  not look like a code is passed over. Logs carry metrics (model, status, duration, tokens, a known finish reason) and
  that code, never content or the key. An answer envelope above 16 MB
  is not read.

## Use

```csharp
var factory = new IntelligenceProviderFactoryOpenAI();        // or load IntelligenceProviderPluginOpenAI
var provider = factory.Create(
    new IntelligenceConnection { BaseUrl = "http://lab-machine:11434/v1", ModelId = "gemma3:27b" },
    IntelligenceKeySourceFixed.NONE);
var answer = await provider.SendAsync(new IntelligenceRequest { Content = "...", Schema = "{...}", MaximumOutputTokens = 8000 });
```

The plugin registers its factory under the key `openai`; it reads no settings and no key at registration. A local
server's context length is its own setting (Ollama: `OLLAMA_CONTEXT_LENGTH`; LM Studio: when the model is loaded): a
prompt longer than it is cut by the server, not refused.

## Conversations and streams (1.2.0)

The provider is also an `IIntelligenceStreamingProvider`: over Chat Completions for a compatible server, as this part
says, and over the Responses API for OpenAI's own service, as the next one does. A person's text and images, the model's
tool calls, each tool's answer as a `tool` message (a failed one marked `[error] `: the protocol has no flag), the tools
as functions. A stream is asked again only before its answer began. OpenAI's own service is known to call tools; a
compatible server's capabilities are unknown until the host states them. Images in a tool's answer are refused: the protocol has no
place for them, and the agent sends them in a message right after the answers. A call
a server sends without an id gets one of its own, unique in the conversation. An error said inside a stream fails it
with its category (`rate_limit` as `Throttled`, `server_error` as `Unavailable`, any other as `Rejected`); a stream
line longer than 4 MB is refused while it is read, and a body that breaks off after its headers is `Network`.

## Conversations with OpenAI's own service (3.4.0)

`ConverseAsync` and `StreamAsync` of a connection to `api.openai.com` go to `POST /responses`. OpenAI's present models
refuse tools together with reasoning on Chat Completions, and some of them cannot be asked not to reason, so an assistant
with tools got no answer there. `SendAsync` has no tools and stays where it was, and so does every compatible server.

- **The service keeps nothing** (`store: false`): the model's reasoning comes back encrypted, travels in the message's
  `Continuation`, and is given back before the text or the call it led to, with the `phase` of each text. Another
  provider's reasoning is not sent. Should the service refuse to take its own back (`invalid_encrypted_content`), the turn
  is asked once more without it, and the answer has `IsContinuationDropped`.
- **The instructions go as the first message**, not in the field of their name: some models keep only messages in the
  cache. The cache is on by itself, and writing to it costs more than plain input:
  `IntelligenceConnection.IsPromptCached = false` turns it off, for conversations of one request.
  `IntelligenceUsage.CachedInputTokens` and `CacheWriteInputTokens` say what was read and written.
- **Images in a tool's answer, and a schema of the answer beside tools**, are taken. Schemas go with `strict: false`:
  best effort, as before.
- **Not sent:** a seed, which the service refuses. An output limit under 16 goes as 16, the least it takes; the limit
  counts the reasoning too, so a small one can end an answer before its first word.
- **The least thinking:** `Reasoning = None` is asked with `none`, `minimal`, `low` and at last with no effort named, moving
  on only when the service refuses the effort (`reasoning.effort`); what a model took is remembered while the provider
  lives, and its next request begins there. Any other refusal is not asked again.
- **A refusal can come inside an accepted stream** (HTTP 200, then an error). Before anything of the answer came it is
  thrown, as a refusal by status is, with `IsContextFull` for a conversation too long; `Started` is told only once the
  answer began. After that it is the stream's `Failed`.

## The models and the reasons (3.3.0)

The provider is an `IIntelligenceModelCatalog` over `GET {base}/models`. An OpenAI-compatible service gives names and
nothing more, so a model's context and capabilities stay unknown; the list, or why there is none (the key refused, nobody
at the address, an answer that is no list of models), is how a host checks a connection. `Descriptor.IsHosted` is false
for an address of this machine or its network. A limit says how long to wait where the service did, in full, however long
the retries waited themselves; a conversation the service refused as too long says so (`IsContextFull`), and is not asked
again with less effort; a model it does not have, `IsModelMissing`. A server that cuts a long prompt instead of refusing it (Ollama) says nothing.

## Namespaces (3.0.0)

The provider, its factory and its plugin stay in this package's root namespace; the contract's types moved by kind
(`OutWit.Shared.Intelligence.Providers.Interfaces`, `.Model`, `.Exceptions`, `.Utils`).

## 3.4.0

OpenAI's own service over the Responses API, as above, and what a host may notice:
[MIGRATION.md](https://github.com/dmitrat/Shared/blob/main/Intelligence/MIGRATION.md).

## 3.3.0

The models and the reasons, as above. OpenAI's own cache needs no marks and is counted as before.

## 3.1.0

A streamed refusal (`delta.refusal`) ends the answer as `Refused`, as a whole answer's does, whatever else came with it.
A call's name that comes in a later fragment than its id is taken. Two calls of one answer that a server gave the same
id never merge: the second gets an id of its own. The stream's bound counts the bytes that came over the wire, not the
characters. A `Retry-After` said as a date is honoured as one said in seconds, within the same 30 seconds.
