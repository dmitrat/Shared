# OutWit.Shared.Intelligence.Provider.Ollama

Models on your own machine or in your own network for OutWit hosts, over Ollama's own API and behind the vendor-neutral
contract of `OutWit.Shared.Intelligence.Providers`. Plain HTTP, no vendor SDK.

Ollama also speaks the OpenAI-compatible protocol, and `OutWit.Shared.Intelligence.Provider.OpenAI` talks to it. For a
conversation with tools that is not enough: over that protocol the context a model is loaded with cannot be set, a
conversation that does not fit loses its beginning in silence, and what a model can do is not said.

```csharp
var factory = new IntelligenceProviderFactoryOllama();        // or load IntelligenceProviderPluginOllama
var provider = factory.Create(new IntelligenceConnection
{
    BaseUrl = "http://lab-machine:11434",                     // null: http://127.0.0.1:11434
    ModelId = "gemma4:12b", ContextTokens = 32768, KeepLoaded = TimeSpan.FromMinutes(30)
}, IntelligenceKeySourceFixed.NONE);

var model = await ((IIntelligenceModelCatalog)provider).FindAsync("gemma4:12b");
// null: not installed, or nobody at the address; model.IsLoaded: false: the first answer comes late
```

The plugin registers its factory under the key `ollama`; it reads no settings and no key at registration.

## The context

- **Set `ContextTokens`.** Without it the server chooses by its video memory, and on a machine with less than 24 GB that
  is 4,096 tokens: the descriptions of a few dozen tools fill it before the first word. A larger context needs more
  memory; `FindAsync` says the most the model takes (`ContextTokens`) and what this connection gets of it
  (`GivenContextTokens`: its own number, or what the model is loaded with). The size is the connection's: another one
  loads the model anew.
- **Nothing is cut in silence.** By default Ollama makes a long conversation fit by dropping its beginning, the
  instructions among it, and says nothing. This provider asks it not to (`truncate` and `shift` off): a conversation that
  does not fit is refused with `IsContextFull` before the model reads a word, and an answer that reaches the end of the
  context stops as `ContextFull`. Servers of versions that do not know these two members ignore them; checked with 0.40.26.
- `MaximumOutputTokens` counts the model's thinking too, and prompt and answer share the context. A small model that cannot
  be quiet may think a thousand tokens before a short structured answer: leave it room, or it ends as `OutputLimit` with
  nothing said.

## A model that is loading, or missing

- A model not in memory is loaded by the first request, which takes from seconds to minutes. The stream then begins with
  `ModelLoading`, and up to five minutes are added to the connection's timeout. `KeepLoaded` says how long the server keeps
  the model after an answer (its own choice is five minutes).
- A model the server has not installed is a failure with `IsModelMissing`; this provider installs nothing.
- Nobody at the address is `Network`. Under the name `localhost` a server that listens on IPv4 only may be found after a
  wait of two seconds a connection: the default address is by number.

## What goes, and what does not

- **Tools and images** go as the API has them; a tool's answer may hold images too, for a model that sees. The API has no
  choice of a tool (`Required` and `Specific` are refused before anything is sent) and no error flag for a tool's answer,
  which is marked `[error] `.
- **Capabilities** are the model's own, as the server reports them: known once the server was asked (`FindAsync`, or the
  first request), `Unknown` before. An image for a model that does not see, or tools for one that does not call them, are
  refused before anything is sent.
- **An image costs what the model says.** How many tokens a picture becomes is not a setting of the API: Gemma 4 gave
  about 260 to any picture larger than a few hundred pixels. A wide one is read better cut into several.
- **Thinking.** `Reasoning` is asked for in the values the model takes; one that cannot be quiet is not asked to be, since
  it would then think aloud in its answer. The thinking is kept on its message (`Continuation`) and given back between the
  tool calls of its own turn, not in later turns, as the makers of the models ask.
- **Structured answers:** a request's JSON schema becomes `format`; not together with tools.
- **Nothing leaves your network unless its name says so.** Ollama can pass a model on to its own cloud: such a model
  (`gpt-oss:120b-cloud`) makes `Descriptor.IsHosted` true and is `IsRemote` in the list. A server that passes on a model
  whose name does not say so is not asked: the host was told that nothing leaves.
- **The key** is optional and goes as `Authorization: Bearer`: Ollama itself takes none, a proxy before it may.
- **Retries** of 408, 409, 429, 5xx and dropped connections, as many as the connection allows. A failure carries a category
  and the HTTP status, never the server's text; logs carry metrics only.
