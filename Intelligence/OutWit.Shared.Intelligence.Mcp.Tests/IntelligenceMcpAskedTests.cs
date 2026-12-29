using System.Text;
using System.Text.Json.Nodes;
using ModelContextProtocol.Protocol;

namespace OutWit.Shared.Intelligence.Mcp.Tests;

/// <summary>
/// What a program that comes later is told of the agent.
/// </summary>
[TestFixture]
public class IntelligenceMcpAskedTests
{
    #region Constants

    private const string GREETING = """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2099-01-01","capabilities":{},"clientInfo":{"name":"agent","version":"1"}}}""";

    private const string GREETED = """{"jsonrpc":"2.0","method":"notifications/initialized"}""";

    private static readonly RequestId BRIDGE = new("bridge");

    #endregion

    #region Introduction Tests

    [Test]
    public void AProgramIsGreetedInTheRevisionAgreedOnTest()
    {
        var asked = new IntelligenceMcpAsked();
        Hear(asked, GREETING);
        var early = asked.Introduction(BRIDGE);

        var isPassed = asked.IsPassed(new JsonRpcResponse { Id = new RequestId(1), Result = JsonNode.Parse("""{"protocolVersion":"2025-11-25"}""") }, isOfProgram: false);
        Hear(asked, GREETED);
        var (greeting, isGreeted, _) = asked.Introduction(BRIDGE);

        Assert.That((early.Greeting, early.IsGreeted), Is.EqualTo(((JsonRpcRequest?)null, false)), "nothing is agreed on yet");
        Assert.That((isPassed, isGreeted, greeting!.Id), Is.EqualTo((true, true, BRIDGE)));
        Assert.That(greeting.Params!["protocolVersion"]!.GetValue<string>(), Is.EqualTo("2025-11-25"), "not the agent's first wish: the program may know it, and the agent was told another");
        Assert.That(greeting.Params["clientInfo"]!["name"]!.GetValue<string>(), Is.EqualTo("agent"));
    }

    #endregion

    #region Tools

    private static void Hear(IntelligenceMcpAsked asked, string line)
    {
        var bytes = Encoding.UTF8.GetBytes(line);
        asked.Hear(IntelligenceMcpLines.Parse(bytes), bytes, isProgramThere: false);
    }

    #endregion
}
