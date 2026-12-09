# OutWit.Shared.Intelligence.Provider.Anthropic

Claude for OutWit hosts, behind the vendor-neutral contract of `OutWit.Shared.Intelligence.Providers`, through the
official Anthropic SDK.

- **Structured answers:** a request's JSON schema becomes the Messages API's `output_config.format`, cut to what
  Claude's structured outputs take (1.1.1), as Anthropic's Python and TypeScript SDKs cut it: every object closed,
  `oneOf` read as `anyOf`, and the constraints Claude refuses with HTTP 400 (an array's counts but a minimum of 0
  or 1, items by place, a number's bounds, a string's length and pattern, a format it does not know) said in the
  field's description instead. The caller checks the answer against its own schema.
- **Thinking kept out of the answer's limit:** thinking tokens count against the same output limit, so every model
  that thinks by default is asked to think least (`between_tools`, `disabled`, or `effort: low`, by family; dated
  snapshots included). Earlier models keep their default, which is no thinking.
- **A caller's effort (1.1.0):** a request's `Reasoning` of `Low`, `Medium` or `High` is Claude's `effort` of that
  name, the model's own thinking left as it is; `Default` and `None` are the least thinking above (the latest
  models cannot turn it off altogether). A request's `Temperature` and `Seed` are not sent: Claude's API takes no
  sampling parameters (from API version 2026-10-21 it refuses them on every model).
- **Retries** of 408, 409, 429, 5xx, dropped connections and timed-out attempts, by the SDK, as many as the
  connection allows: a request that keeps timing out waits up to (retries + 1) times the connection's timeout, and
  each attempt may be billed. A long answer wants a longer timeout or a stream.
- **Nothing leaks:** a failure carries a category and the HTTP status, never the vendor's body; logs carry
  metrics (model, status, duration, tokens, a known stop reason), never content or the key. The base URL is always
  set, so no environment variable can send the key elsewhere, and the SDK's OpenTelemetry spans hold metadata only,
  whatever `ANTHROPIC_OPEN_TELEMETRY_TRACES_CONTENT_MODE` says.

## Use

```csharp
var factory = new IntelligenceProviderFactoryAnthropic();     // or load IntelligenceProviderPluginAnthropic
var provider = factory.Create(new IntelligenceConnection { ModelId = "claude-sonnet-5-5" }, keySource, logger);
var answer = await provider.SendAsync(new IntelligenceRequest
{
    Label = "planning", Instructions = "...", Content = "...", Schema = "{...}", MaximumOutputTokens = 2000
});
```

The plugin registers its factory under the key `anthropic`; it reads no settings and no key at registration. A
request may ask for at most 16,000 output tokens, since requests are not streamed.

## Conversations and streams (1.2.0)

The provider is also an `IIntelligenceStreamingProvider`: messages, images, tool uses and tool results (images too) go as the
Messages API has them; a person's message right after the tools' answers is one user turn with them, and an empty text
is not sent (a tool's empty answer is a result without content). The model's thinking is kept on its message and given
back where it stood among the text and the tool uses, as it came, and only to Claude; an answer cut short keeps none.
A streamed turn may ask for up to 64,000 output tokens, and a stream silent for the connection's timeout fails with
`Timeout`; an error the stream says (`overloaded_error`, ...) fails it with its category. A final-answer schema is not
sent with tools. A model that thinks (Sonnet 5.5, Opus 5.5, Fable and Mythos, or any model asked for an effort) takes
no forced choice of a tool: `Required` or `Specific` is refused before anything is sent
(`IntelligenceCapabilityException`), and the provider's `Capabilities` say so for its connection's model.

## Namespaces (3.0.0)

The provider, its factory and its plugin stay in this package's root namespace; the contract's types moved by kind
(`OutWit.Shared.Intelligence.Providers.Interfaces`, `.Model`, `.Exceptions`, `.Utils`).

## 3.1.0

Two tool uses of one answer that came with the same id never merge: the second gets an id of its own. A tool use whose
input came whole in its `content_block_start`, with no fragment after it, has that input. A thinking block's text and
signature are gathered once, at the block's end, not rebuilt with every fragment.
