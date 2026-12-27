using System.Runtime.CompilerServices;
using OutWit.Shared.Intelligence.Providers;
using OutWit.Shared.Intelligence.Providers.Interfaces;
using OutWit.Shared.Intelligence.Providers.Model;

namespace OutWit.Shared.Intelligence.Agent.Tests.Fakes;

/// <summary>
/// A model that answers from a script, one answer a request, and records every request: what the runtime sent is
/// asserted, never what a real model might have said. Streams its text in two halves when asked to stream.
/// </summary>
internal sealed class ScriptedProvider : IIntelligenceStreamingProvider
{
    #region Fields

    private readonly Queue<Func<IntelligenceConversationRequest, IntelligenceConversationResponse>> m_script = new();

    private int m_ids;

    #endregion

    #region Functions

    public ScriptedProvider Then(Func<IntelligenceConversationRequest, IntelligenceConversationResponse> answer)
    {
        m_script.Enqueue(answer);
        return this;
    }

    public ScriptedProvider ThenCall(string name, string arguments, string id = "")
    {
        // The id is fixed when the answer is scripted, so every call of a script has its own.
        var callId = string.IsNullOrEmpty(id) ? "call_" + m_ids++ : id;
        return Then(_ => Calls((callId, name, arguments)));
    }

    public ScriptedProvider ThenSay(string text, IntelligenceConversationStopKind stop = IntelligenceConversationStopKind.Complete)
    {
        return Then(_ => new IntelligenceConversationResponse
        {
            Message = new IntelligenceMessage { Role = IntelligenceRole.Assistant, Parts = [new IntelligenceTextPart(text)] }, Stop = stop, ModelId = "scripted",
            Usage = new IntelligenceUsage { InputTokens = 10, OutputTokens = 5 }
        });
    }

    public static IntelligenceConversationResponse Calls(params (string Id, string Name, string Arguments)[] calls)
    {
        return new IntelligenceConversationResponse
        {
            Message = new IntelligenceMessage { Role = IntelligenceRole.Assistant, Parts = calls.Select(call => (IntelligencePart)new IntelligenceToolCallPart(call.Id, call.Name, call.Arguments)).ToList() },
            Stop = IntelligenceConversationStopKind.ToolCalls, ModelId = "scripted", Usage = new IntelligenceUsage { InputTokens = 10, OutputTokens = 5 }
        };
    }

    public async Task<IntelligenceConversationResponse> ConverseAsync(IntelligenceConversationRequest request, CancellationToken cancellationToken = default)
    {
        Requests.Add(request.Clone());
        if (Failure is { } failure)
            throw failure;

        if (Delay is { } delay)
            await Task.Delay(delay, cancellationToken);

        if (m_script.Count == 0)
            throw new InvalidOperationException("the script ran out");

        return m_script.Dequeue()(request);
    }

    public async IAsyncEnumerable<IntelligenceStreamEvent> StreamAsync(IntelligenceConversationRequest request, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        Streamed++;
        var assembler = new IntelligenceStreamAssembler(request.CorrelationId);
        if (Loads is { } loads)
        {
            yield return assembler.ModelLoading();
            await Task.Delay(loads, cancellationToken);
        }

        yield return assembler.Started();
        var response = await ConverseAsync(request, cancellationToken);
        var text = response.Message.Text;
        if (text.Length > 0)
        {
            yield return assembler.Text(text[..(text.Length / 2)])!;
            if (BreaksAfterText is { } broken)
                throw broken;

            yield return assembler.Text(text[(text.Length / 2)..])!;
        }

        yield return new IntelligenceStreamEvent { Kind = IntelligenceStreamEventKind.Completed, Response = response };
    }

    public Task<IntelligenceResponse> SendAsync(IntelligenceRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    #endregion

    #region Properties

    public List<IntelligenceConversationRequest> Requests { get; } = [];

    public int Streamed { get; private set; }

    public Exception? Failure { get; set; }

    public Exception? BreaksAfterText { get; set; }

    public TimeSpan? Delay { get; set; }

    public TimeSpan? Loads { get; set; }

    public IntelligenceCapabilities Capabilities { get; set; } = IntelligenceCapabilities.Known((IntelligenceCapability.ToolCalling, IntelligenceCapabilityState.Supported));

    public string ProviderKey => "scripted";

    public IntelligenceDescriptor Descriptor => new() { ProviderKey = "scripted", DisplayName = "Scripted" };

    #endregion
}
