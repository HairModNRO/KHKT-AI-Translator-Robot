using System.Collections.Concurrent;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using TranslatorProxy.History;
using TranslatorProxy.Pipeline;
using TranslatorProxy.Robots;

namespace TranslatorProxy.Tests;

public class ConversationSocketTests
{
    sealed class SpyStt : ISpeechToText
    {
        public readonly ConcurrentQueue<int> HistoryCounts = new();
        int _n;
        public Task<SttResult> TranscribeAsync(short[] pcm, RobotSettings settings, IReadOnlyList<ContextTurn> history, CancellationToken ct)
        {
            HistoryCounts.Enqueue(history.Count);
            return Task.FromResult(new SttResult($"Câu số {Interlocked.Increment(ref _n)}", "vi"));
        }
    }

    static async Task<RobotTestClient> HelloAsync(WebApplicationFactory<Program> f, string boot)
    {
        var c = await RobotTestClient.ConnectAsync(f);
        await c.SendJsonAsync($$"""{"type":"hello","fw":"t","boot":"{{boot}}"}""");
        await c.WaitForAsync("config");
        return c;
    }

    static async Task SayAsync(RobotTestClient c)
    {
        await c.SendJsonAsync("""{"type":"start"}""");
        await c.SendToneAsync(300);
        await c.SendJsonAsync("""{"type":"end"}""");
        await c.WaitForAsync("tts_end");
        await c.WaitForAsync("state", RobotStates.Idle);
    }

    [Fact]
    public async Task Context_Grows_KeptOnSameBoot_ClearedOnNewBoot()
    {
        var stt = new SpyStt();
        await using var f = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseSetting("Audio:TtsSpeed", "1");
            b.ConfigureTestServices(s => s.AddSingleton<ISpeechToText>(stt));
        });
        await using (var c = await HelloAsync(f, "aaaa0001"))
        {
            await SayAsync(c);
            await SayAsync(c);
            await c.CloseAsync();
        }
        await using (var c = await HelloAsync(f, "aaaa0001"))
        {
            await SayAsync(c);
            await c.CloseAsync();
        }
        await using (var c = await HelloAsync(f, "bbbb0002"))
        {
            await SayAsync(c);
            await c.CloseAsync();
        }
        Assert.Equal([0, 1, 2, 0], stt.HistoryCounts.ToArray());
    }

    [Fact]
    public async Task HistoryEnabled_StoresUtterances()
    {
        string path = Path.Combine(Path.GetTempPath(), $"history-{Guid.NewGuid():N}.db");
        await using (var f = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseSetting("Audio:TtsSpeed", "1");
            b.UseSetting("History:Enabled", "true");
            b.UseSetting("History:Db", path);
        }))
        {
            await using var c = await HelloAsync(f, "cccc0003");
            await SayAsync(c);
            await f.Services.GetRequiredService<HistoryDb>().FlushAsync();
        }
        using var db = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path};Pooling=False");
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT robot_id, boot, route FROM utterances";
        using var r = cmd.ExecuteReader();
        Assert.True(r.Read());
        Assert.Equal(("robot-01", "cccc0003", "mock"), (r.GetString(0), r.GetString(1), r.GetString(2)));
        Assert.False(r.Read());
    }
}
