using System.Net.WebSockets;
using System.Text.Json;
using TranslatorProxy.Robots;

namespace TranslatorProxy.Tests;

public class AppSocketTests
{
    static bool IsState(JsonElement m, bool online, string? state = null) =>
        m.GetProperty("type").GetString() == "state" && m.GetProperty("online").GetBoolean() == online &&
        (state is null || m.GetProperty("state").GetString() == state);

    [Fact]
    public async Task WrongKey_IsRejectedWith401()
    {
        await using var f = AppTestHost.Factory();
        var ex = await Assert.ThrowsAnyAsync<Exception>(() => AppTestClient.ConnectAsync(f, "sai-khoa"));
        Assert.Contains("401", ex.Message);
    }

    [Fact]
    public async Task NoKeyConfigured_IsRejectedWith503()
    {
        await using var f = AppTestHost.Factory(("App:Key", ""), ("App:KeyFile", Path.Combine(Path.GetTempPath(), $"no-app-{Guid.NewGuid():N}.txt")));
        var ex = await Assert.ThrowsAnyAsync<Exception>(() => AppTestClient.ConnectAsync(f));
        Assert.Contains("503", ex.Message);
    }

    [Fact]
    public async Task Connect_SendsSnapshotOfKnownRobots()
    {
        await using var f = AppTestHost.Factory();
        await using var robot = await RobotTestClient.ConnectAsync(f);
        await robot.SendJsonAsync("""{"type":"hello","fw":"test-1","boot":"b7"}""");
        await robot.WaitForAsync("config");

        await using var app = await AppTestClient.ConnectAsync(f);
        var first = await app.NextJsonAsync();
        Assert.True(IsState(first, true, RobotStates.Idle));
        Assert.Equal("robot-01", first.GetProperty("robot").GetString());
        Assert.Equal("test-1", first.GetProperty("fw").GetString());
        Assert.Equal("b7", first.GetProperty("boot").GetString());
    }

    [Fact]
    public async Task Events_FollowRobotStatesUtteranceAndDisconnect()
    {
        await using var f = AppTestHost.Factory();
        await using var app = await AppTestClient.ConnectAsync(f);
        var robot = await RobotTestClient.ConnectAsync(f);
        await robot.SendJsonAsync("""{"type":"hello","fw":"test-1"}""");
        await robot.WaitForAsync("config");
        await app.WaitForAsync(m => IsState(m, true) && m.GetProperty("fw").GetString() == "test-1");

        await robot.SendJsonAsync("""{"type":"start"}""");
        await app.WaitForAsync(m => IsState(m, true, RobotStates.Listening));
        await robot.SendToneAsync(1000);
        await robot.SendJsonAsync("""{"type":"end"}""");
        var u = await app.WaitForAsync(m => m.GetProperty("type").GetString() == "utterance");
        Assert.Equal("robot-01", u.GetProperty("robot").GetString());
        Assert.StartsWith("Xin chào", u.GetProperty("srcText").GetString());
        Assert.Equal("en", u.GetProperty("tgtLang").GetString());
        Assert.Equal("mock", u.GetProperty("route").GetString());
        Assert.True(u.GetProperty("times").GetProperty("tts").GetInt32() >= 0);
        Assert.Equal(JsonValueKind.Null, u.GetProperty("cost").ValueKind);
        await app.WaitForAsync(m => IsState(m, true, RobotStates.Speaking));
        await robot.WaitForAsync("state", RobotStates.Idle);

        await robot.CloseAsync();
        await robot.DisposeAsync();
        await app.WaitForAsync(m => IsState(m, false));
    }

    [Fact]
    public async Task ClientClose_IsAnsweredWithClose()
    {
        await using var f = AppTestHost.Factory();
        await using var app = await AppTestClient.ConnectAsync(f);
        await app.CloseAsync();
        Assert.Equal(WebSocketState.Closed, app.State);
    }
}
