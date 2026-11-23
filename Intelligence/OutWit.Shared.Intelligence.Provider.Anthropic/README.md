# OutWit.Shared.Intelligence.Provider.Anthropic

Claude for OutWit hosts, behind the vendor-neutral contract of `OutWit.Shared.Intelligence.Providers`, through the
official Anthropic SDK.

- **Structured answers:** a request's JSON schema becomes the Messages API's `output_config.format`.
- **Thinking kept out of the answer's limit:** thinking tokens count against the same output limit, so every model
  that thinks by default is asked to think least (`between_tools`, `disabled`, or `effort: low`, by family; dated
  snapshots included). Earlier models keep their default, which is no thinking.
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
