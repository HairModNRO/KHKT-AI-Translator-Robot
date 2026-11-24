using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using System.Collections.Concurrent;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using TranslatorProxy.Audio;
using TranslatorProxy.Pipeline;
using TranslatorProxy.Robots;

namespace TranslatorProxy.Tests;

public class RobotControlApiTests
{
    const string Settings = "/api/robots/robot-01/settings";
    const string Say = "/api/robots/robot-01/say";

    static async Task<RobotTestClient> RobotAsync(WebApplicationFactory<Program> f)
    {
        var c = await RobotTestClient.ConnectAsync(f);
        await c.SendJsonAsync("""{"type":"hello","fw":"t"}""");
        await c.WaitForAsync("config");
        return c;
    }

    static async Task<JsonElement> BodyAsync(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();

    [Fact]
    public async Task PutSettings_SendsConfigToRobot_AndGetShowsIt()
    {
        await using var f = AppTestHost.Factory();
        await using var robot = await RobotAsync(f);
        var http = AppTestHost.Client(f);

        var r = await http.PutAsJsonAsync(Settings, new { volume = 40, direction = "to-vi", target = "ko" });

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var body = await BodyAsync(r);
        Assert.Equal(40, body.GetProperty("volume").GetInt32());
        Assert.Equal("to-vi", body.GetProperty("direction").GetString());
        Assert.Equal("ko", body.GetProperty("target").GetString());
        var config = await robot.WaitForAsync("config");
        Assert.Equal(40, config.GetProperty("volume").GetInt32());
        Assert.Equal("to-vi", config.GetProperty("dir").GetString());
        var info = await http.GetFromJsonAsync<JsonElement>("/api/robots/robot-01");
        Assert.Equal(40, info.GetProperty("volume").GetInt32());
        Assert.Equal("to-vi", info.GetProperty("direction").GetString());
        Assert.Equal("ko", info.GetProperty("target").GetString());
    }

    [Fact]
    public async Task GetRobot_Defaults_AutoAndEnglish()
    {
        await using var f = AppTestHost.Factory();
        var info = await AppTestHost.Client(f).GetFromJsonAsync<JsonElement>("/api/robots/robot-01");
        Assert.Equal("auto", info.GetProperty("direction").GetString());
        Assert.Equal("en", info.GetProperty("target").GetString());
    }

    [Fact]
    public async Task PutSettings_PartialUpdate_KeepsOtherFields_MapsLegacyDirection()
    {
        await using var f = AppTestHost.Factory();
        var http = AppTestHost.Client(f);
        await http.PutAsJsonAsync(Settings, new { volume = 30, target = "ja" });
        var body = await BodyAsync(await http.PutAsJsonAsync(Settings, new { direction = "vi-en" }));
        Assert.Equal(30, body.GetProperty("volume").GetInt32());
        Assert.Equal("from-vi", body.GetProperty("direction").GetString());
        Assert.Equal("ja", body.GetProperty("target").GetString());
    }

    [Fact]
    public async Task PutSettings_VolumeAboveMax_IsClampedInResponse()
    {
        await using var f = AppTestHost.Factory(("Robot:MaxVolume", "70"));
        var body = await BodyAsync(await AppTestHost.Client(f).PutAsJsonAsync(Settings, new { volume = 90 }));
        Assert.Equal(70, body.GetProperty("volume").GetInt32());
    }

    [Theory]
    [InlineData("""{"volume":101}""", "volume_invalid")]
    [InlineData("""{"volume":-1}""", "volume_invalid")]
    [InlineData("""{"direction":"vi-vi"}""", "direction_invalid")]
    [InlineData("""{"direction":"en-ko"}""", "direction_invalid")]
    [InlineData("""{"target":"xx"}""", "target_invalid")]
    [InlineData("""{"target":"vi"}""", "target_invalid")]
    [InlineData("""{"target":"KO"}""", "target_invalid")]
    public async Task PutSettings_Invalid_Returns400(string json, string error)
    {
        await using var f = AppTestHost.Factory();
        var r = await AppTestHost.Client(f).PutAsync(Settings, new StringContent(json, Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal(error, (await BodyAsync(r)).GetProperty("error").GetString());
    }

    [Fact]
    public async Task PutSettings_UnknownRobot_Returns404()
    {
        await using var f = AppTestHost.Factory();
        var r = await AppTestHost.Client(f).PutAsJsonAsync("/api/robots/khong-co/settings", new { volume = 10 });
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task Say_PlaysOnRobot_ThenBusyReturns409()
    {
        await using var f = AppTestHost.Factory();
        await using var robot = await RobotAsync(f);
        var http = AppTestHost.Client(f);

        var first = await http.PostAsJsonAsync(Say, new { text = "one two three four five six", lang = "en" });
        var second = await http.PostAsJsonAsync(Say, new { text = "seven", lang = "en" });

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.True((await BodyAsync(first)).GetProperty("ms").GetInt32() > 0);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        await robot.WaitForAsync("tts_start");
        await robot.WaitForAsync("tts_end");
        await robot.WaitForAsync("state", RobotStates.Idle);
        Assert.True(robot.BinaryBytes > 0);
    }

    [Fact]
    public async Task Say_RobotOffline_Returns404()
    {
        await using var f = AppTestHost.Factory();
        var r = await AppTestHost.Client(f).PostAsJsonAsync(Say, new { text = "hi", lang = "en" });
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        Assert.Equal("robot_offline", (await BodyAsync(r)).GetProperty("error").GetString());
    }

    [Fact]
    public async Task Say_EmptyText_Returns400()
    {
        await using var f = AppTestHost.Factory();
        await using var robot = await RobotAsync(f);
        var r = await AppTestHost.Client(f).PostAsJsonAsync(Say, new { text = "  ", lang = "vi" });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal("text_empty", (await BodyAsync(r)).GetProperty("error").GetString());
    }

    [Fact]
    public async Task Say_TextTooLong_Returns400()
    {
        await using var f = AppTestHost.Factory();
        await using var robot = await RobotAsync(f);
        var r = await AppTestHost.Client(f).PostAsJsonAsync(Say, new { text = new string('a', RobotSay.MaxSayChars + 1), lang = "en" });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal("text_too_long", (await BodyAsync(r)).GetProperty("error").GetString());
    }

    [Fact]
    public async Task Say_WrongKey_Returns401()
    {
        await using var f = AppTestHost.Factory();
        var r = await AppTestHost.Client(f, "sai").PostAsJsonAsync(Say, new { text = "hi", lang = "en" });
        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }

    sealed class LangTts : ITextToSpeech
    {
        public readonly ConcurrentQueue<string> Langs = new();

        public Task<TtsAudio> SynthesizeAsync(string text, string lang, CancellationToken ct)
        {
            Langs.Enqueue(lang);
            return Task.FromResult(new TtsAudio(new short[1600], Pcm.SampleRate));
        }
    }

    [Theory]
    [InlineData("ko", "ko")]
    [InlineData("vi", "vi")]
    [InlineData("ar", "ar")]
    [InlineData("xx", "en")]
    [InlineData(null, "en")]
    public async Task Say_PassesSupportedLangToTts(string? lang, string expected)
    {
        var tts = new LangTts();
        await using var f = AppTestHost.Factory().WithWebHostBuilder(b =>
            b.ConfigureTestServices(s => s.AddSingleton<ITextToSpeech>(tts)));
        await using var robot = await RobotAsync(f);

        var r = await AppTestHost.Client(f).PostAsJsonAsync(Say, new { text = "xin chào", lang });

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(expected, Assert.Single(tts.Langs));
        await robot.WaitForAsync("tts_end");
    }
}
