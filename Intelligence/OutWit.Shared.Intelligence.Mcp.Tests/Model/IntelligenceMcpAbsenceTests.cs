using OutWit.Shared.Intelligence.Mcp.Model;

namespace OutWit.Shared.Intelligence.Mcp.Tests.Model;

/// <summary>
/// The words as a value: a copy is the same, and every one of them counts.
/// </summary>
[TestFixture]
public class IntelligenceMcpAbsenceTests
{
    #region Tests

    [Test]
    public void ACopyIsTheSameTest()
    {
        Assert.That(Absence().Clone().Is(Absence()), Is.True);
        Assert.That(Absence().Clone().Server, Is.Not.SameAs(Absence().Server));
    }

    [Test]
    public void EveryWordCountsTest()
    {
        IntelligenceMcpAbsence[] others = [Absence(name: "x"), Absence(message: "x"), Absence(notAllowed: "x"), Absence(interrupted: "x")];

        Assert.That(others.Select(other => other.Is(Absence())), Is.All.False);
        Assert.That(others.Select(other => other.Clone().Is(other)), Is.All.True);
    }

    #endregion

    #region Tools

    private static IntelligenceMcpAbsence Absence(string name = "n", string message = "m", string notAllowed = "a", string interrupted = "i")
    {
        return new IntelligenceMcpAbsence { Server = new IntelligenceMcpServerOptions { Name = name }, Message = message, NotAllowedMessage = notAllowed, InterruptedMessage = interrupted };
    }

    #endregion
}
