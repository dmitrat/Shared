# OutWit.Shared.Intelligence.Provider.OpenAI

Any OpenAI-compatible Chat Completions service for OutWit hosts, behind the vendor-neutral contract of
`OutWit.Shared.Intelligence.Providers`: OpenAI's own service, and the servers people run on their own machines.
Plain HTTP, no vendor SDK.

| Service | Base URL | Key |
|---|---|---|
| OpenAI | default (`https://api.openai.com/v1`) | required |
| Ollama | `http://host:11434/v1` | none |
| LM Studio | `http://host:1234/v1` | none |
| vLLM, llama.cpp server | `http://host:port/v1` | as the server is set up |

- **Structured answers:** a request's JSON schema becomes `response_format: json_schema`.
- **The output limit** goes as `max_completion_tokens` to OpenAI's own service (its newer models refuse `max_tokens`)
  and as `max_tokens` to every other server.
- **Thinking, temperature and seed (1.1.0):** a request's `Reasoning` goes as `reasoning_effort` (`none`, `low`,
  `medium`, `high`; nothing for `Default`), which Ollama and LM Studio honour too (`none` turns a model's thinking
  off; Ollama ignores its own `think` field on this endpoint); `Temperature` and `Seed` go as `temperature` and
  `seed` when set. A model that thinks to the output limit stops with `OutputLimit` and no answer: the same request
  with `Reasoning = None` is the usual way on.
- **The least thinking a model takes (1.1.1):** OpenAI's own models differ in it (gpt-5.1 and later `none`, gpt-5
  `minimal`, the o-series `low`), so a request with `Reasoning = None` that OpenAI's own service refuses (HTTP 400) is
  asked again with `minimal`, then `low`; a refusal of all three is the refusal. Other servers get `none` once.
- **Retries** of 408, 409, 429, 5xx and dropped connections, as many as the connection allows, waiting what the
  service's `Retry-After` asks (at most 30 s) or 0.5 s doubling to 8 s. A refused request (other 4xx) and a timeout
  are not retried.
- **Nothing leaks:** a failure carries a category and the HTTP status, never the service's body; logs carry metrics
  (model, status, duration, tokens, a known finish reason), never content or the key. An answer envelope above 16 MB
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

The provider is also an `IIntelligenceStreamingProvider` over Chat Completions: a person's text and images, the model's
tool calls, each tool's answer as a `tool` message (a failed one marked `[error] `: the protocol has no flag), the tools
as functions. A stream is asked again only before its answer began. OpenAI's own service is known to call tools; a
compatible server's capabilities are unknown until the host states them. Images in a tool's answer are refused.
