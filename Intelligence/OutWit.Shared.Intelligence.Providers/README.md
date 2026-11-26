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
| `IntelligenceTransportException` | no answer: `NotConfigured`, `AccessDenied`, `Rejected`, `Throttled`, `Unavailable`, `Network`, `Timeout`, with the HTTP status when there was one |
| `IntelligenceEnvelopeException` | an answer whose envelope could not be read |

## Why a factory per connection

Email and storage hosts pick one provider by configuration and the provider reads its own key. A model host differs:
a user picks a vendor for each run, and a server may serve many users' keys at once. So every loaded plugin registers
its factory, the host keeps them all and picks one by `ProviderKey`, and the key reaches the provider only through the
key source, once a request.

```csharp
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
  servers people run themselves (Ollama, LM Studio, vLLM, llama.cpp).
