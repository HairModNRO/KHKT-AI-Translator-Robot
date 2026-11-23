using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using TranslatorProxy.History;
using TranslatorProxy.Pipeline;
using TranslatorProxy.Pipeline.Offline;
using TranslatorProxy.Pipeline.OpenRouter;
using TranslatorProxy.Robots;

namespace TranslatorProxy.Tests;

public class OfflineRouteTests
{
    sealed class FakeOffline(string heard) : IOfflineSpeech
    {
        public int TtsCalls;
        public Task<SttResult> TranscribeAsync(short[] pcm, string? lang, CancellationToken ct) => Task.FromResult(new SttResult(heard, "vi"));
        public Task<string> TranslateAsync(string text, string from, string to, CancellationToken ct) => Task.FromResult($"[nllb] {text}");
        public Task<short[]> SynthesizeAsync(string text, string lang, CancellationToken ct) { TtsCalls++; return Task.FromResult(new short[1600]); }
    }

    static WebApplicationFactory<Program> Factory(FakeOffline fake, string db) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseSetting("Offline:Enabled", "true");
            b.UseSetting("Offline:PhraseDb", db);
            b.UseSetting("Audio:TtsSpeed", "1");
            b.ConfigureTestServices(s => s.AddSingleton<IOfflineSpeech>(fake));
        });

    static async Task<Utterance> SpeakAsync(WebApplicationFactory<Program> f)
    {
        await using var c = await RobotTestClient.ConnectAsync(f);
        await c.SendJsonAsync("""{"type":"hello","fw":"test"}""");
        await c.WaitForAsync("config");
        await c.SendJsonAsync("""{"type":"start"}""");
        await c.SendToneAsync(1000);
        await c.SendJsonAsync("""{"type":"end"}""");
        await c.WaitForAsync("tts_end");
        await c.WaitForAsync("state", "idle");
        var store = (InMemoryRobotStore)f.Services.GetRequiredService<IRobotStore>();
        return Assert.Single(store.GetUtterances("robot-01"));
    }

    [Fact]
    public async Task PhraseInDb_AnsweredFromDb_SpokenByPiper()
    {
        var fake = new FakeOffline("Xin chào!");
        await using var f = Factory(fake, TestPhraseDb.Create(("Xin chào", "Hello", 3.0)));
        var u = await SpeakAsync(f);
        Assert.Equal(("Xin chào!", "Hello", "ok"), (u.SourceText, u.TranslatedText, u.Status));
        Assert.Equal(1, fake.TtsCalls);
    }

    [Fact]
    public async Task PhraseNotInDb_TranslatedOffline()
    {
        var fake = new FakeOffline("Một câu lạ");
        await using var f = Factory(fake, TestPhraseDb.Create(("Xin chào", "Hello", 3.0)));
        var u = await SpeakAsync(f);
        Assert.Equal("[nllb] Một câu lạ", u.TranslatedText);
    }

    [Fact]
    public async Task MissingDb_StillTranslatesOffline()
    {
        var fake = new FakeOffline("Xin chào");
        await using var f = Factory(fake, Path.Combine(Path.GetTempPath(), "khong-co.db"));
        var u = await SpeakAsync(f);
        Assert.Equal("[nllb] Xin chào", u.TranslatedText);
    }

    [Fact]
    public async Task CorruptDb_StillTranslatesOffline()
    {
        string bad = Path.Combine(Path.GetTempPath(), $"hong-{Guid.NewGuid():N}.db");
        File.WriteAllText(bad, "this is not a sqlite database");
        var fake = new FakeOffline("Xin chào");
        await using var f = Factory(fake, bad);
        var u = await SpeakAsync(f);
        Assert.Equal("[nllb] Xin chào", u.TranslatedText);
    }

    [Fact]
    public async Task OfflineWithOpenRouter_OnlineAnswerRoutedOpenRouter()
    {
        var fake = new FakeOffline("Một câu lạ");
        var h = new OpenRouterTests.Handler((req, _) => req.RequestUri!.AbsolutePath.EndsWith("/audio/speech")
            ? OpenRouterTests.PcmResponse(new short[2400])
            : OpenRouterTests.Json(new System.Text.Json.Nodes.JsonObject
            {
                ["choices"] = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject
                {
                    ["message"] = new System.Text.Json.Nodes.JsonObject { ["content"] = """{"lang":"vi","text":"Một câu lạ","translation":"A strange sentence"}""" },
                }),
            }.ToJsonString()));
        string history = Path.Combine(Path.GetTempPath(), $"history-{Guid.NewGuid():N}.db");
        await using (var f = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseSetting("Offline:Enabled", "true");
            b.UseSetting("Offline:PhraseDb", TestPhraseDb.Create(("Xin chào", "Hello", 3.0)));
            b.UseSetting("OpenRouter:Enabled", "true");
            b.UseSetting("OpenRouter:ApiKey", "test-key");
            b.UseSetting("OpenRouter:BaseUrl", "http://or.test/api/v1");
            b.UseSetting("History:Enabled", "true");
            b.UseSetting("History:Db", history);
            b.UseSetting("Audio:TtsSpeed", "1");
            b.ConfigureTestServices(s =>
            {
                s.AddSingleton<IOfflineSpeech>(fake);
                s.AddHttpClient<OpenRouterClient>().ConfigurePrimaryHttpMessageHandler(() => h);
            });
        }))
        {
            var u = await SpeakAsync(f);
            Assert.Equal(("Một câu lạ", "A strange sentence"), (u.SourceText, u.TranslatedText));
            await f.Services.GetRequiredService<HistoryDb>().FlushAsync();
        }
        Assert.Equal(0, fake.TtsCalls);
        Assert.Equal(new[] { "http://or.test/api/v1/chat/completions", "http://or.test/api/v1/audio/speech" }, h.Seen.Select(x => x.Url));
        using var db = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={history};Pooling=False");
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT route FROM utterances";
        Assert.Equal("openrouter", cmd.ExecuteScalar());
    }
}
