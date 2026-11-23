using Microsoft.Extensions.Logging.Abstractions;
using TranslatorProxy.History;

namespace TranslatorProxy.Tests;

public class HistoryQueryTests
{
    static readonly DateTimeOffset At = DateTimeOffset.Parse("2026-11-23T10:00:00Z");

    static HistoryEntry Entry(string robot, string src, string tgt) =>
        new(robot, "b1", At, "vi", src, "en", tgt, "openrouter", 1500);

    static async Task<HistoryDb> SeedAsync()
    {
        var h = new HistoryDb(Path.Combine(Path.GetTempPath(), $"history-{Guid.NewGuid():N}.db"), NullLogger.Instance);
        h.Add(Entry("robot-01", "Xin chào", "Hello"));
        h.Add(Entry("robot-02", "Cảm ơn", "Thank you"));
        h.Add(Entry("robot-01", "Giảm 50% giá", "Half price"));
        h.Add(Entry("robot-01", "Tạm biệt", "Goodbye"));
        await h.FlushAsync();
        return h;
    }

    [Fact]
    public async Task Query_NewestFirst_WithLimitAndCursor()
    {
        await using var h = await SeedAsync();
        var page = h.Query(null, null, null, 2);
        Assert.Equal(new[] { "Tạm biệt", "Giảm 50% giá" }, page.Select(r => r.SourceText));
        var rest = h.Query(null, null, page[^1].Id, 10);
        Assert.Equal(new[] { "Cảm ơn", "Xin chào" }, rest.Select(r => r.SourceText));
    }

    [Fact]
    public async Task Query_FiltersByRobot()
    {
        await using var h = await SeedAsync();
        Assert.Equal(new[] { "Cảm ơn" }, h.Query("robot-02", null, null, 10).Select(r => r.SourceText));
    }

    [Theory]
    [InlineData("hello", "Xin chào")]
    [InlineData("biệt", "Tạm biệt")]
    [InlineData("%", "Giảm 50% giá")]
    public async Task Query_TextMatchesSourceOrTarget_LiteralWildcards(string q, string expected)
    {
        await using var h = await SeedAsync();
        Assert.Equal(new[] { expected }, h.Query(null, q, null, 10).Select(r => r.SourceText));
    }

    [Fact]
    public async Task Get_ReturnsRowOrNull()
    {
        await using var h = await SeedAsync();
        long id = h.Query("robot-02", null, null, 1)[0].Id;
        var row = h.Get(id);
        Assert.NotNull(row);
        Assert.Equal(new HistoryRow(id, "robot-02", "b1", At, "vi", "Cảm ơn", "en", "Thank you", "openrouter", 1500), row);
        Assert.Null(h.Get(999999));
    }
}
