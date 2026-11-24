using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using TranslatorProxy.History;
using TranslatorProxy.Pipeline.Offline;

namespace TranslatorProxy.Tests;

public class HistoryDbTests
{
    static string TempDb() => Path.Combine(Path.GetTempPath(), $"history-{Guid.NewGuid():N}.db");

    static HistoryEntry Entry(string vi, string en, string route = "gemini", string lang = "vi") => lang == "vi"
        ? new("robot-01", "b1", DateTimeOffset.UtcNow, "vi", vi, "en", en, route, 1200)
        : new("robot-01", "b1", DateTimeOffset.UtcNow, "en", en, "vi", vi, route, 1200);

    [Fact]
    public async Task ForeignPair_IsStoredButNotLearned()
    {
        string path = TempDb();
        await using (var h = new HistoryDb(path, NullLogger.Instance))
        {
            h.Add(new HistoryEntry("robot-01", "b1", DateTimeOffset.UtcNow, "vi", "Xin chào", "ko", "안녕하세요", "openrouter", 1200));
            h.Add(new HistoryEntry("robot-01", "b1", DateTimeOffset.UtcNow, "ja", "こんにちは", "vi", "Xin chào", "openrouter", 1200));
            await h.FlushAsync();
        }
        Assert.Equal(2, Scalar(path, "SELECT COUNT(*) FROM utterances"));
        Assert.Equal(0, Scalar(path, "SELECT COUNT(*) FROM phrases"));
    }

    static long Scalar(string path, string sql)
    {
        using var db = new SqliteConnection($"Data Source={path};Pooling=False");
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    [Fact]
    public async Task Add_StoresEveryUtterance_LearnsOnlyGemini()
    {
        string path = TempDb();
        await using (var h = new HistoryDb(path, NullLogger.Instance))
        {
            h.Add(Entry("Xin chào", "Hello"));
            h.Add(Entry("Cảm ơn", "Thanks", "offline-mt"));
            h.Add(Entry("Tạm biệt", "Goodbye", "db-exact"));
            await h.FlushAsync();
        }
        Assert.Equal(3, Scalar(path, "SELECT COUNT(*) FROM utterances"));
        Assert.Equal(1, Scalar(path, "SELECT COUNT(*) FROM phrases"));
        Assert.Equal(1, Scalar(path, "SELECT COUNT(*) FROM phrases WHERE vi_norm = 'xin chào' AND source = 'gemini'"));
    }

    [Fact]
    public async Task RepeatedPair_IncrementsWeight_NewestTextWins_BothDirections()
    {
        string path = TempDb();
        await using (var h = new HistoryDb(path, NullLogger.Instance))
        {
            h.Add(Entry("Xin chào!", "Hello!"));
            h.Add(Entry("xin chào", "hello", lang: "en"));
            await h.FlushAsync();
        }
        Assert.Equal(1, Scalar(path, "SELECT COUNT(*) FROM phrases"));
        Assert.Equal(2, Scalar(path, "SELECT CAST(weight AS INTEGER) FROM phrases"));
        Assert.Equal(1, Scalar(path, "SELECT COUNT(*) FROM phrases WHERE vi = 'xin chào' AND en = 'hello'"));
    }

    [Fact]
    public async Task LearnedPairs_AreFoundByPhraseBook_ExactAndFuzzy()
    {
        string path = TempDb();
        await using var h = new HistoryDb(path, NullLogger.Instance);
        h.Add(Entry("Hôm nay trời đẹp quá", "The weather is so nice today"));
        await h.FlushAsync();
        using var book = new PhraseBook(h.Path, 0.9);
        Assert.Equal(new PhraseMatch("Hôm nay trời đẹp quá", "The weather is so nice today", 1.0), book.Find("hôm nay trời đẹp quá", "vi"));
        var fuzzy = book.Find("Hôm nay trời đẹp quá à", "vi");
        Assert.NotNull(fuzzy);
        Assert.Equal("The weather is so nice today", fuzzy.Translation);
        Assert.Equal(new PhraseMatch("The weather is so nice today", "Hôm nay trời đẹp quá", 1.0), book.Find("the weather is so nice today", "en"));
    }

    [Fact]
    public async Task Tts_RoundTrips_KeyIncludesLangAndVoice()
    {
        string path = TempDb();
        var pcm = new short[4001];
        for (int i = 0; i < pcm.Length; i++) pcm[i] = (short)(8000 * Math.Sin(2 * Math.PI * 440 * i / 16000.0));
        await using var h = new HistoryDb(path, NullLogger.Instance);
        Assert.Null(h.FindTts("Hello", "en", "Kore"));
        h.PutTts("Hello", "en", "Kore", pcm);
        await h.FlushAsync();
        var got = h.FindTts("Hello", "en", "Kore");
        Assert.NotNull(got);
        Assert.Equal(pcm.Length, got.Length);
        Assert.True(got.Skip(200).Zip(pcm.Skip(200)).Max(p => Math.Abs(p.First - p.Second)) < 2000);
        Assert.Null(h.FindTts("Hello", "en", "Puck"));
        Assert.Null(h.FindTts("Hello", "vi", "Kore"));
        await h.FlushAsync();
        Assert.Equal(1, Scalar(path, "SELECT hits FROM tts_cache"));
    }

    [Fact]
    public async Task CorruptTts_IsDeleted_AndMisses()
    {
        string path = TempDb();
        await using var h = new HistoryDb(path, NullLogger.Instance);
        h.PutTts("Hello", "en", "Kore", new short[100]);
        await h.FlushAsync();
        using (var db = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "UPDATE tts_cache SET samples = 999999";
            cmd.ExecuteNonQuery();
        }
        Assert.Null(h.FindTts("Hello", "en", "Kore"));
        await h.FlushAsync();
        Assert.Equal(0, Scalar(path, "SELECT COUNT(*) FROM tts_cache"));
    }

    [Fact]
    public async Task Reopen_KeepsData()
    {
        string path = TempDb();
        await using (var h = new HistoryDb(path, NullLogger.Instance))
        {
            h.Add(Entry("Xin chào", "Hello"));
            await h.FlushAsync();
        }
        await using (var h = new HistoryDb(path, NullLogger.Instance))
        {
            h.Add(Entry("Xin chào", "Hello"));
            await h.FlushAsync();
        }
        Assert.Equal(2, Scalar(path, "SELECT COUNT(*) FROM utterances"));
        Assert.Equal(2, Scalar(path, "SELECT CAST(weight AS INTEGER) FROM phrases"));
    }

    [Fact]
    public async Task OpenRouterRoute_IsLearnedLikeGemini()
    {
        string path = TempDb();
        await using (var h = new HistoryDb(path, NullLogger.Instance))
        {
            h.Add(Entry("Cảm ơn nhé", "Thanks a lot", "openrouter"));
            await h.FlushAsync();
        }
        Assert.Equal(1, Scalar(path, "SELECT COUNT(*) FROM phrases WHERE vi_norm = 'cảm ơn nhé'"));
    }
}
