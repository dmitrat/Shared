using OutWit.Shared.Intelligence.Mcp.Model;
using OutWit.Shared.Intelligence.Mcp.Tests.Fakes;
using OutWit.Shared.Intelligence.Tools;
using OutWit.Shared.Intelligence.Tools.Model;

namespace OutWit.Shared.Intelligence.Mcp.Tests.Model;

/// <summary>
/// The options as a value: a copy is the same, and every one of them counts.
/// </summary>
[TestFixture]
public class IntelligenceMcpServerOptionsTests
{
    #region Constants

    private static readonly Func<IntelligenceToolCatalogEntry, bool> ALL = _ => true;

    private static readonly WindowBroker WINDOW = new((_, _) => Task.FromResult<IntelligenceToolApproval?>(null));

    #endregion

    #region Tests

    [Test]
    public void ACopyIsTheSameTest()
    {
        Assert.That(Options().Clone().Is(Options()), Is.True);
        Assert.That(Options().Clone().Offers, Is.SameAs(ALL));
        Assert.That(Options().Clone().Approvals, Is.SameAs(WINDOW));
    }

    [Test]
    public void EveryOptionCountsTest()
    {
        IntelligenceMcpServerOptions[] others =
        [
            Options(name: "x"), Options(title: "x"), Options(version: "x"), Options(instructions: "x"), Options(origin: "x"), Options(principal: null),
            Options(grace: 9), Options(isAll: false), Options(isAsked: false)
        ];

        Assert.That(others.Select(other => other.Is(Options())), Is.All.False);
        Assert.That(others.Select(other => other.Clone().Is(other)), Is.All.True);
    }

    [Test]
    public void AServerHasANameTest()
    {
        var registry = new IntelligenceToolRegistry();

        Assert.That(() => new IntelligenceMcpServer(registry, new IntelligenceToolDispatcher(registry), new IntelligenceMcpServerOptions { Name = " " }), Throws.ArgumentException);
    }

    #endregion

    #region Tools

    private static IntelligenceMcpServerOptions Options(string name = "n", string title = "t", string version = "1", string instructions = "i", string origin = "o", string? principal = "p",
        int grace = 2, bool isAll = true, bool isAsked = true)
    {
        return new IntelligenceMcpServerOptions
        {
            Name = name, Title = title, Version = version, Instructions = instructions, Origin = origin, Principal = principal, Grace = TimeSpan.FromSeconds(grace),
            Offers = isAll ? ALL : null, Approvals = isAsked ? WINDOW : null
        };
    }

    #endregion
}
