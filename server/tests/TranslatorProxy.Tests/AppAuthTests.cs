using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace TranslatorProxy.Tests;

public class AppAuthTests
{
    static string MissingFile() => Path.Combine(Path.GetTempPath(), $"no-app-{Guid.NewGuid():N}.txt");

    static async Task<string?> ErrorAsync(HttpResponseMessage r) =>
        (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString();

    [Fact]
    public async Task Api_WithoutKeyHeader_Returns401()
    {
        await using var f = AppTestHost.Factory();
        var r = await AppTestHost.Client(f, null).GetAsync("/api/robots/robot-01");
        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }

    [Fact]
    public async Task Api_WrongKey_Returns401()
    {
        await using var f = AppTestHost.Factory();
        var r = await AppTestHost.Client(f, "sai-khoa").GetAsync("/api/robots/robot-01");
        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
        Assert.Equal("unauthorized", await ErrorAsync(r));
    }

    [Fact]
    public async Task Api_NoKeyConfigured_Returns503()
    {
        await using var f = AppTestHost.Factory(("App:Key", ""), ("App:KeyFile", MissingFile()));
        var r = await AppTestHost.Client(f).GetAsync("/api/robots/robot-01");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, r.StatusCode);
        Assert.Equal("app_key_missing", await ErrorAsync(r));
    }

    [Fact]
    public async Task Api_KeyFromFile_IsAccepted()
    {
        string file = Path.Combine(Path.GetTempPath(), $"app-{Guid.NewGuid():N}.txt");
        await File.WriteAllTextAsync(file, "\n  file-key  \n");
        await using var f = AppTestHost.Factory(("App:Key", ""), ("App:KeyFile", file));
        var r = await AppTestHost.Client(f, "file-key").GetAsync("/api/robots/robot-01");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
    }

    [Fact]
    public async Task Health_StaysOpenWithoutKey()
    {
        await using var f = AppTestHost.Factory();
        Assert.Equal(HttpStatusCode.OK, (await AppTestHost.Client(f, null).GetAsync("/health")).StatusCode);
    }

    [Fact]
    public async Task GetRobot_Offline_ReturnsDefaults()
    {
        await using var f = AppTestHost.Factory();
        var j = await AppTestHost.Client(f).GetFromJsonAsync<JsonElement>("/api/robots/robot-01");
        Assert.Equal("robot-01", j.GetProperty("id").GetString());
        Assert.False(j.GetProperty("online").GetBoolean());
        Assert.Equal("idle", j.GetProperty("state").GetString());
        Assert.Equal(100, j.GetProperty("volume").GetInt32());
        Assert.Equal("auto", j.GetProperty("direction").GetString());
        Assert.Equal(JsonValueKind.Null, j.GetProperty("fw").ValueKind);
        Assert.Equal(JsonValueKind.Null, j.GetProperty("boot").ValueKind);
    }

    [Fact]
    public async Task GetRobot_Online_ShowsFwAndBoot()
    {
        await using var f = AppTestHost.Factory();
        await using var c = await RobotTestClient.ConnectAsync(f);
        await c.SendJsonAsync("""{"type":"hello","fw":"test-1","boot":"b7"}""");
        await c.WaitForAsync("config");
        var j = await AppTestHost.Client(f).GetFromJsonAsync<JsonElement>("/api/robots/robot-01");
        Assert.True(j.GetProperty("online").GetBoolean());
        Assert.Equal("test-1", j.GetProperty("fw").GetString());
        Assert.Equal("b7", j.GetProperty("boot").GetString());
    }

    [Fact]
    public async Task GetRobot_Unknown_Returns404()
    {
        await using var f = AppTestHost.Factory();
        var r = await AppTestHost.Client(f).GetAsync("/api/robots/khong-co");
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        Assert.Equal("robot_unknown", await ErrorAsync(r));
    }
}
