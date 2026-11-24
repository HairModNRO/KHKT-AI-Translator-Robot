using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using TranslatorProxy.Robots;

namespace TranslatorProxy.Tests;

public class TestSayTests
{
    [Fact]
    public async Task TestSay_PlaysTextOnConnectedRobot()
    {
        await using var f = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseSetting("Audio:TtsSpeed", "1"));
        await using var c = await RobotTestClient.ConnectAsync(f);
        await c.SendJsonAsync("""{"type":"hello","fw":"t"}""");
        await c.WaitForAsync("config");

        var resp = await f.CreateClient().PostAsJsonAsync("/test/say", new { text = "one two three", lang = "en" });

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        await c.WaitForAsync("state", RobotStates.Speaking);
        await c.WaitForAsync("tts_start");
        await c.WaitForAsync("tts_end");
        await c.WaitForAsync("state", RobotStates.Idle);
        Assert.True(c.BinaryBytes > 0);
    }

    [Fact]
    public async Task TestSay_RobotOffline_Returns404()
    {
        await using var f = new WebApplicationFactory<Program>();
        var resp = await f.CreateClient().PostAsJsonAsync("/test/say", new { text = "hi", lang = "en", robot = "khong-co" });
        Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
    }

    [Fact]
    public async Task TestSay_UnsupportedLang_Returns400()
    {
        await using var f = new WebApplicationFactory<Program>();
        await using var c = await RobotTestClient.ConnectAsync(f);
        await c.SendJsonAsync("""{"type":"hello","fw":"t"}""");
        await c.WaitForAsync("config");

        var resp = await f.CreateClient().PostAsJsonAsync("/test/say", new { text = "annyeong", lang = "ko" });

        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        var body = await resp.Content.ReadAsStringAsync();
        Assert.Contains("lang_unsupported", body);
        Assert.Contains("ko", body);
    }
}
