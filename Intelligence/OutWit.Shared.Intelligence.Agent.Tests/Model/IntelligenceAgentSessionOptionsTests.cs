using OutWit.Shared.Intelligence.Agent.Model;
using OutWit.Shared.Intelligence.Agent.Tests.Fakes;
using OutWit.Shared.Intelligence.Providers.Model;

namespace OutWit.Shared.Intelligence.Agent.Tests.Model;

/// <summary>
/// The options of a session and a person's turn as values: a copy is the same and owns what it holds, the services it
/// names are the same ones.
/// </summary>
[TestFixture]
public class IntelligenceAgentSessionOptionsTests
{
    #region Model Tests

    [Test]
    public void OptionsCloneIsTheSameAndOwnsItsBudgetTest()
    {
        var options = new IntelligenceAgentSessionOptions
        {
            Provider = new ScriptedProvider(), ModelId = "m", Instructions = "Be brief.", Reasoning = IntelligenceReasoning.Low,
            Budget = new IntelligenceAgentBudget { MaximumToolCalls = 3 }, Context = [new FixedState("page", "x")], Principal = "p", Origin = "o", Label = "l"
        };

        var copy = options.Clone();
        copy.Budget.MaximumToolCalls = 4;

        Assert.That(options.Clone().Is(options), Is.True);
        Assert.That(copy.Provider, Is.SameAs(options.Provider));
        Assert.That(options.Budget.MaximumToolCalls, Is.EqualTo(3));
        Assert.That(copy.Is(options), Is.False);
    }

    [Test]
    public void UserTurnCloneIsTheSameTest()
    {
        var turn = new IntelligenceUserTurn("Look") { Images = [new IntelligenceImagePart("image/png", [1, 2, 3])] };

        var copy = turn.Clone();

        Assert.That(copy.Is(turn), Is.True);
        Assert.That(copy.Images[0], Is.Not.SameAs(turn.Images[0]));
        Assert.That(new IntelligenceUserTurn("Other").Is(turn), Is.False);
    }

    #endregion
}
