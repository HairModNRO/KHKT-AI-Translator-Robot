using Microsoft.Extensions.Options;
using TranslatorProxy.History;

namespace TranslatorProxy.Tests;

public class ConversationContextTests
{
    static ConversationContext Make(int turns = 20) => new(Options.Create(new HistoryOptions { ContextTurns = turns }));

    static ContextTurn Turn(int i) => new("vi", $"câu {i}", "en", $"sentence {i}");

    [Fact]
    public void Append_KeepsLastTurns_OldestFirst()
    {
        var c = Make();
        c.OnHello("r", "b1");
        for (int i = 1; i <= 21; i++) c.Append("r", Turn(i));
        var recent = c.Recent("r");
        Assert.Equal(20, recent.Count);
        Assert.Equal(Turn(2), recent[0]);
        Assert.Equal(Turn(21), recent[^1]);
    }

    [Fact]
    public void SameBoot_KeepsTurns_NewOrMissingBoot_Clears()
    {
        var c = Make();
        c.OnHello("r", "b1");
        c.Append("r", Turn(1));
        c.OnHello("r", "b1");
        Assert.Single(c.Recent("r"));
        c.OnHello("r", "b2");
        Assert.Empty(c.Recent("r"));
        c.Append("r", Turn(2));
        c.OnHello("r", null);
        Assert.Empty(c.Recent("r"));
    }

    [Fact]
    public void Robots_AreIndependent_UnknownRobotIsEmpty()
    {
        var c = Make();
        c.Append("a", Turn(1));
        Assert.Single(c.Recent("a"));
        Assert.Empty(c.Recent("b"));
    }

    [Fact]
    public void Recent_ReturnsSnapshot()
    {
        var c = Make();
        c.Append("r", Turn(1));
        var snap = c.Recent("r");
        c.Append("r", Turn(2));
        Assert.Single(snap);
    }

    [Fact]
    public void ZeroTurns_StoresNothing()
    {
        var c = Make(0);
        c.Append("r", Turn(1));
        Assert.Empty(c.Recent("r"));
    }

    [Theory]
    [InlineData("gemini", true)]
    [InlineData("db-exact", true)]
    [InlineData("learned-exact", true)]
    [InlineData("mock", true)]
    [InlineData("azure", true)]
    [InlineData("google", true)]
    [InlineData("offline-mt", false)]
    [InlineData("db-fuzzy", false)]
    [InlineData("learned-fuzzy", false)]
    public void IsTrusted_ExcludesOfflineMtAndFuzzyRoutes(string route, bool trusted) =>
        Assert.Equal(trusted, ConversationContext.IsTrusted(route));
}
