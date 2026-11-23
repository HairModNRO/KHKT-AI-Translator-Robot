using System.Text.Json;
using System.Threading.Channels;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using TranslatorProxy.Dashboard;
using TranslatorProxy.Pipeline;
using TranslatorProxy.Robots;

namespace TranslatorProxy.Tests;

public class AppEventsTests
{
    static async Task<JsonElement> WaitAsync(ChannelReader<string> reader, Func<JsonElement, bool> match)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (true)
        {
            using var doc = JsonDocument.Parse(await reader.ReadAsync(cts.Token));
            var m = doc.RootElement.Clone();
            if (match(m)) return m;
        }
    }

    static bool Is(JsonElement m, string type) => m.GetProperty("type").GetString() == type;

    [Fact]
    public void Status_UnknownRobot_IsOfflineIdle()
    {
        Assert.Equal(new RobotStatus("robot-01", false, RobotStates.Idle, null, null), new AppEvents().Status("robot-01"));
    }

    [Fact]
    public async Task Online_State_Offline_UpdateStatusAndPublish()
    {
        var events = new AppEvents();
        using var sub = events.Subscribe();
        events.Online("robot-01", true, "fw-1", "b1");
        events.State("robot-01", RobotStates.Speaking);
        events.Online("robot-01", false);

        var first = await WaitAsync(sub.Reader, m => Is(m, "state"));
        Assert.Equal("robot-01", first.GetProperty("robot").GetString());
        Assert.True(first.GetProperty("online").GetBoolean());
        Assert.Equal("fw-1", first.GetProperty("fw").GetString());
        Assert.Equal("b1", first.GetProperty("boot").GetString());
        Assert.Equal("speaking", (await WaitAsync(sub.Reader, m => Is(m, "state"))).GetProperty("state").GetString());
        var last = await WaitAsync(sub.Reader, m => Is(m, "state"));
        Assert.False(last.GetProperty("online").GetBoolean());
        Assert.Equal("idle", last.GetProperty("state").GetString());
        Assert.Equal(new RobotStatus("robot-01", false, RobotStates.Idle, "fw-1", "b1"), events.Status("robot-01"));
        Assert.Single(events.Statuses());
    }

    [Fact]
    public void SlowSubscriber_KeepsNewestEvents()
    {
        var events = new AppEvents();
        using var sub = events.Subscribe();
        for (int i = 0; i < AppEvents.SubscriberCapacity + 6; i++) events.Online("robot-01", true, $"fw-{i}");
        int count = 0;
        string? firstFw = null;
        while (sub.Reader.TryRead(out var json))
        {
            using var doc = JsonDocument.Parse(json);
            firstFw ??= doc.RootElement.GetProperty("fw").GetString();
            count++;
        }
        Assert.Equal(AppEvents.SubscriberCapacity, count);
        Assert.Equal("fw-6", firstFw);
    }

    [Fact]
    public void DisposedSubscription_StopsReceiving()
    {
        var events = new AppEvents();
        var sub = events.Subscribe();
        sub.Dispose();
        events.State("robot-01", RobotStates.Listening);
        Assert.False(sub.Reader.TryRead(out _));
    }

    [Fact]
    public async Task Utterance_IsPublishedWithRouteTimesAndCost()
    {
        var events = new AppEvents();
        using var sub = events.Subscribe();
        var at = DateTimeOffset.Parse("2026-11-23T10:00:00Z");
        var result = new PipelineResult("vi", "en", "Xin chào", "Hello", [], [],
            new AudioStats(1000, 900, -3, 0, 0, -60, 0, false), new StageTimes(5, 1500, 0, 800), "openrouter", 0.0002);
        events.Utterance("robot-01", result, 1000, at);

        var u = await WaitAsync(sub.Reader, m => Is(m, "utterance"));
        Assert.Equal("robot-01", u.GetProperty("robot").GetString());
        Assert.Equal(at, u.GetProperty("at").GetDateTimeOffset());
        Assert.Equal("vi", u.GetProperty("srcLang").GetString());
        Assert.Equal("Xin chào", u.GetProperty("srcText").GetString());
        Assert.Equal("en", u.GetProperty("tgtLang").GetString());
        Assert.Equal("Hello", u.GetProperty("tgtText").GetString());
        Assert.Equal("openrouter", u.GetProperty("route").GetString());
        Assert.Equal(1000, u.GetProperty("audioMs").GetInt32());
        Assert.Equal(1500, u.GetProperty("times").GetProperty("stt").GetInt32());
        Assert.Equal(800, u.GetProperty("times").GetProperty("tts").GetInt32());
        Assert.Equal(0.0002, u.GetProperty("cost").GetDouble());
    }

    [Fact]
    public async Task RobotSession_PublishesOnlineStateUtteranceAndOffline()
    {
        await using var f = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseSetting("Audio:TtsSpeed", "1"));
        var events = f.Services.GetRequiredService<AppEvents>();
        using var sub = events.Subscribe();
        var c = await RobotTestClient.ConnectAsync(f);
        await c.SendJsonAsync("""{"type":"hello","fw":"test-1","boot":"b7"}""");
        await c.WaitForAsync("config");
        Assert.Equal(new RobotStatus("robot-01", true, RobotStates.Idle, "test-1", "b7"), events.Status("robot-01"));

        await c.SendJsonAsync("""{"type":"start"}""");
        await WaitAsync(sub.Reader, m => Is(m, "state") && m.GetProperty("state").GetString() == RobotStates.Listening);
        await c.SendToneAsync(1000);
        await c.SendJsonAsync("""{"type":"end"}""");
        var u = await WaitAsync(sub.Reader, m => Is(m, "utterance"));
        Assert.StartsWith("Xin chào", u.GetProperty("srcText").GetString());
        Assert.Equal("mock", u.GetProperty("route").GetString());
        await c.WaitForAsync("state", RobotStates.Idle);

        await c.CloseAsync();
        await c.DisposeAsync();
        await WaitAsync(sub.Reader, m => Is(m, "state") && !m.GetProperty("online").GetBoolean());
        Assert.False(events.Status("robot-01").Online);
    }
}
