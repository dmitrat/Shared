using OutWit.Shared.Intelligence.Agent.Interfaces;
using OutWit.Shared.Intelligence.Agent.Model;

namespace OutWit.Shared.Intelligence.Agent.Tests.Fakes;

/// <summary>
/// A review that decides as the test says and keeps every record it was shown.
/// </summary>
internal sealed class ScriptedReview(Func<IntelligenceTurnRecord, IntelligenceAnswerVerdict> decide) : IIntelligenceAnswerReview
{
    #region Functions

    public ValueTask<IntelligenceAnswerVerdict> ReviewAsync(IntelligenceTurnRecord turn, CancellationToken cancellationToken)
    {
        Records.Add(turn);
        return new ValueTask<IntelligenceAnswerVerdict>(decide(turn));
    }

    #endregion

    #region Properties

    public List<IntelligenceTurnRecord> Records { get; } = [];

    #endregion
}
