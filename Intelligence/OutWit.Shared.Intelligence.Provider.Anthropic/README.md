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
back where it stood among the text and the tool uses, as it came, and only to Claude; an answer that broke off
(`Incomplete`) keeps none.
A streamed turn may ask for up to 64,000 output tokens, and a stream silent for the connection's timeout fails with
`Timeout`; an error the stream says (`overloaded_error`, ...) fails it with its category. A final-answer schema is not
sent with tools. The latest models (Opus and Sonnet 5.5 and 5.6, Fable and Mythos 5.1 and 5.2) take no forced choice of
a tool, whatever their thinking: `Required` or `Specific` is refused before anything is sent
(`IntelligenceCapabilityException`), and the provider's `Capabilities` say so for its connection's model.

**The application's words (3.3.0).** A message of the application (`IntelligenceMessage.IsFromHost`) goes as a `system`
message inside the conversation, right after a person's turn that says whose words follow, where Claude takes one: Opus
4.8 and later, Sonnet 5.5 and 5.6, Haiku 5.5, Fable and Mythos 5 and later. For other models, beside the tools' answers
and before a person's words it is text in the person's turn, said to be the application's.

**Thinking and what came before it (3.3.0).** The latest models take a thinking block back only after the instructions,
the tools and the messages it first came after; when any of that changed, the request is refused with HTTP 400. A host
keeps a conversation by adding to it and changing nothing (`OutWit.Shared.Intelligence.Agent` does). A conversation whose
beginning did change, for one held by an older version of the application, is not lost: the provider asks once more and
lets the service drop the thinking it would not take (`thinking.block_binding.prefix_mismatch_behavior: "drop_block"`,
under its beta header), or, for a request that turned thinking off, sends none of it. The answer then has
`IsContinuationDropped`: a host that keeps the history lets go of the continuations of the messages it sent. No other
refusal is asked again.

**The cache of what was already sent (3.3.0).** A conversation asks Claude to keep the tools with the instructions, and
the messages so far, so its next request pays a fraction for them: at most four marks (`cache_control`), on a summary the conversation goes on from, after the
instructions (or the last tool, without any) and on the last block of the last two user turns, the second being where the
request before ended. Writing to the cache costs a quarter more than plain input, reading a tenth of it or less; a
beginning shorter than the model's minimum is not kept, without an error. `IntelligenceConnection.IsPromptCached = false`
asks for nothing to be kept, for a host whose conversations are one request long. `IntelligenceUsage.CachedInputTokens`
says what was read, `CacheWriteInputTokens` (3.4.0) what was written. One-shot requests (`SendAsync`) are not marked.

**A summary Claude makes itself (3.3.0).** A request with `IsCompaction` asks Claude to sum up the conversation
(`compaction: {"type": "summarize"}`, beta `compact-2026-09-04`), with the same instructions, tools and messages, so what
was cached still holds. The signed block goes back first of all, as it came, and what follows it stays word for word with
its thinking. Opus 4.6 and later, Sonnet 4.6 and later, Haiku 5.5, Fable and Mythos 5 and later do that; for the others
`Capabilities` says no and the request is refused before anything is sent. The summary's tokens, which Claude counts
apart, are the response's `Usage`. A model that takes no such block reads the summary as text, and so does Claude when it
refuses to take one back: the request is asked once more, with `IsContinuationDropped`.

**Tools Claude looks for first (3.3.0).** A tool with `IsDeferred` goes with `defer_loading`, and Claude's own search
(`tool_search_tool_bm25_20251119`, no beta) stands before those: they are read, paid for and held to only once found, so
one may join a conversation or leave it unfound without a refusal. What Claude searched and found is kept with its
message's thinking and goes back where it stood; a search the answer broke off before its result does not, and a tool no
longer declared is taken out of what was found, since the service refuses a name it does not know. The search takes a
tool's name for one word, so its words go after the description: `report_rename` is told with "(report rename)" and is
found by "rename". The models Claude's documentation does not name for it (Sonnet 4.5 and those before 4.5) are told of
every tool at once, and `Capabilities` say so.

**The models (3.3.0).** The provider is an `IIntelligenceModelCatalog`: `ListAsync` and `FindAsync` ask
`GET /v1/models`, which costs no tokens and needs no model chosen. Each model has its name, its context and output limits
and its capabilities as the service reports them (`EndpointReported`); what the service does not say comes from the
model's family.

**Why there was no answer (3.3.0).** A limit says how long to wait where Claude did (`RetryAfter`); a conversation longer
than the model takes says so (`IsContextFull`), and an answer that filled the context ends as `ContextFull`;
a model Claude does not know says so (`IsModelMissing`).

**What was tried with the service itself** (2026-12-27, Haiku 5.5 and Sonnet 5.6): thinking taken back over turns, tool
calls and a conversation kept as text; the refusal of a changed one, asked again; the cache; Claude's summary and the
turns after it; its search among 47 tools; an image in a tool's answer; the list of models.
`IntelligenceUsage.ReasoningTokens` is what Claude counts as thinking, and is in its count of the answer.

## Namespaces (3.0.0)

The provider, its factory and its plugin stay in this package's root namespace; the contract's types moved by kind
(`OutWit.Shared.Intelligence.Providers.Interfaces`, `.Model`, `.Exceptions`, `.Utils`).

## 3.3.0

The cache, the models, the reasons, the summaries and the search among tools, as above, and what a host may notice:
[MIGRATION.md](https://github.com/dmitrat/Shared/blob/main/Intelligence/MIGRATION.md).

The refusal of a changed conversation answered as above. Opus 5.6 and Sonnet 5.6 think least where the answer's limit
asks for it, as their family does. A forced choice of a tool is refused for the models that refuse it and goes to the
others; before, it was refused for every model that thinks. Two texts in a row in a streamed answer stay two parts, as
they came. On .NET 8 and 9 the package asks for a System.Text.Json without known vulnerabilities.

## 3.1.0

Two tool uses of one answer that came with the same id never merge: the second gets an id of its own. A tool use whose
input came whole in its `content_block_start`, with no fragment after it, has that input. A thinking block's text and
signature are gathered once, at the block's end, not rebuilt with every fragment.
