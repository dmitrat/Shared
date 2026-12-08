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
- **Retries** of 408, 409, 429, 5xx and dropped connections, by the SDK, as many as the connection allows.
- **Nothing leaks:** a failure carries a category and the HTTP status, never the vendor's body; logs carry
  metrics (model, status, duration, tokens, a known stop reason), never content or the key. The base URL is always
  set, so no environment variable can send the key elsewhere.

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
Messages API has them; the model's thinking with its tool uses is kept on its message and given back first, as it came,
and only to Claude. A streamed turn may ask for up to 64,000 output tokens. A final-answer schema is not sent with tools.
