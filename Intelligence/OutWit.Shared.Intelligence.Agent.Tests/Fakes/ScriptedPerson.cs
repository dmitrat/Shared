using OutWit.Shared.Intelligence.Agent.Interfaces;
using OutWit.Shared.Intelligence.Agent.Model;

namespace OutWit.Shared.Intelligence.Agent.Tests.Fakes;

/// <summary>
/// A person who answers the model's questions as told, after thinking for a while if told to.
/// </summary>
internal sealed class ScriptedPerson(Func<IntelligenceQuestion, IntelligenceAnswer?> answer) : IIntelligenceQuestionBroker
{
    #region Functions

    public async ValueTask<IntelligenceAnswer?> AskAsync(IntelligenceQuestion question, CancellationToken cancellationToken)
    {
        Asked.Add(question);
        if (Thinking is { } thinking)
            await Task.Delay(thinking, cancellationToken);

        return answer(question);
    }

    #endregion

    #region Properties

    public List<IntelligenceQuestion> Asked { get; } = [];

    public TimeSpan? Thinking { get; init; }

    #endregion
}
