using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using TranslatorProxy.Audio;
using TranslatorProxy.Dashboard;
using TranslatorProxy.History;

namespace TranslatorProxy.Tests;

public class HistoryApiTests
{
    static WebApplicationFactory<Program> Factory() =>
        AppTestHost.Factory(("History:Enabled", "true"), ("History:Db", Path.Combine(Path.GetTempPath(), $"history-{Guid.NewGuid():N}.db")));

    static async Task<HistoryDb> SeedAsync(WebApplicationFactory<Program> f, params (string Src, string Tgt)[] rows)
    {
        var db = f.Services.GetRequiredService<HistoryDb>();
        foreach (var (src, tgt) in rows)
            db.Add(new HistoryEntry("robot-01", "b1", DateTimeOffset.UtcNow, "vi", src, "en", tgt, "openrouter", 1200));
        await db.FlushAsync();
        return db;
    }

    static IEnumerable<string?> Texts(JsonElement page) =>
        page.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("srcText").GetString()).ToList();

    static async Task<string?> ErrorAsync(HttpResponseMessage r) =>
        (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString();

    [Fact]
    public async Task History_QueryTooLong_Returns400()
    {
        await using var f = Factory();
        var r = await AppTestHost.Client(f).GetAsync("/api/history?q=" + new string('a', HistoryApi.MaxQueryChars + 1));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal("query_too_long", await ErrorAsync(r));
    }

    [Fact]
    public async Task History_PagesNewestFirst()
    {
        await using var f = Factory();
        await SeedAsync(f, ("Một", "One"), ("Hai", "Two"), ("Ba", "Three"));
        var http = AppTestHost.Client(f);

        var first = await http.GetFromJsonAsync<JsonElement>("/api/history?limit=2");
        Assert.Equal(new[] { "Ba", "Hai" }, Texts(first));
        long next = first.GetProperty("next").GetInt64();
        Assert.Equal(first.GetProperty("items")[1].GetProperty("id").GetInt64(), next);

        var second = await http.GetFromJsonAsync<JsonElement>($"/api/history?limit=2&before={next}");
        Assert.Equal(new[] { "Một" }, Texts(second));
        Assert.Equal(JsonValueKind.Null, second.GetProperty("next").ValueKind);
        var one = second.GetProperty("items")[0];
        Assert.Equal("robot-01", one.GetProperty("robot").GetString());
        Assert.Equal("b1", one.GetProperty("boot").GetString());
        Assert.Equal("vi", one.GetProperty("srcLang").GetString());
        Assert.Equal("en", one.GetProperty("tgtLang").GetString());
        Assert.Equal("One", one.GetProperty("tgtText").GetString());
        Assert.Equal("openrouter", one.GetProperty("route").GetString());
        Assert.Equal(1200, one.GetProperty("audioMs").GetInt32());
        Assert.True(one.GetProperty("at").GetDateTimeOffset() > DateTimeOffset.UtcNow.AddMinutes(-5));
    }

    [Fact]
    public async Task History_SearchAndRobotFilter()
    {
        await using var f = Factory();
        await SeedAsync(f, ("Một", "One"), ("Hai", "Two"));
        var http = AppTestHost.Client(f);
        Assert.Equal(new[] { "Hai" }, Texts(await http.GetFromJsonAsync<JsonElement>("/api/history?q=two&robot=robot-01")));
        Assert.Empty(Texts(await http.GetFromJsonAsync<JsonElement>("/api/history?robot=robot-02")));
    }

    [Fact]
    public async Task History_LimitIsCappedAt100()
    {
        await using var f = Factory();
        await SeedAsync(f, Enumerable.Range(0, 105).Select(i => ($"Câu {i}", $"Line {i}")).ToArray());
        var page = await AppTestHost.Client(f).GetFromJsonAsync<JsonElement>("/api/history?limit=500");
        Assert.Equal(100, page.GetProperty("items").GetArrayLength());
    }

    [Fact]
    public async Task History_Disabled_Returns503()
    {
        await using var f = AppTestHost.Factory();
        var r = await AppTestHost.Client(f).GetAsync("/api/history");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, r.StatusCode);
        Assert.Equal("history_disabled", await ErrorAsync(r));
    }

    [Fact]
    public async Task Audio_ReturnsCachedWav()
    {
        await using var f = Factory();
        var db = await SeedAsync(f, ("Xin chào", "Hello"));
        var pcm = new short[4001];
        for (int i = 0; i < pcm.Length; i++) pcm[i] = (short)(8000 * Math.Sin(2 * Math.PI * 440 * i / 16000.0));
        db.PutTts("Hello", "en", "Kore", pcm);
        await db.FlushAsync();
        var http = AppTestHost.Client(f);
        long id = (await http.GetFromJsonAsync<JsonElement>("/api/history")).GetProperty("items")[0].GetProperty("id").GetInt64();

        var r = await http.GetAsync($"/api/history/{id}/audio");

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("audio/wav", r.Content.Headers.ContentType!.MediaType);
        Assert.True(WavFile.TryParse(await r.Content.ReadAsByteArrayAsync(), out var wav, out int rate));
        Assert.Equal(Pcm.SampleRate, rate);
        Assert.Equal(pcm.Length, wav.Length);
    }

    [Fact]
    public async Task Audio_NotCachedOrUnknown_Returns404()
    {
        await using var f = Factory();
        await SeedAsync(f, ("Xin chào", "Hello"));
        var http = AppTestHost.Client(f);
        long id = (await http.GetFromJsonAsync<JsonElement>("/api/history")).GetProperty("items")[0].GetProperty("id").GetInt64();

        var missing = await http.GetAsync($"/api/history/{id}/audio");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal("audio_not_cached", await ErrorAsync(missing));

        var unknown = await http.GetAsync("/api/history/999999/audio");
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal("not_found", await ErrorAsync(unknown));
    }

    [Fact]
    public async Task History_WrongKey_Returns401()
    {
        await using var f = Factory();
        Assert.Equal(HttpStatusCode.Unauthorized, (await AppTestHost.Client(f, "sai").GetAsync("/api/history")).StatusCode);
    }
}
