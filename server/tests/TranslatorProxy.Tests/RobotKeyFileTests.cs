using Microsoft.Extensions.Configuration;
using Microsoft.AspNetCore.Mvc.Testing;

namespace TranslatorProxy.Tests;

public class RobotKeyFileTests
{
    static WebApplicationFactory<Program> Factory(string keyFile) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
            b.ConfigureAppConfiguration((_, cfg) =>
                cfg.AddInMemoryCollection(new Dictionary<string, string?> { ["Robot:KeyFile"] = keyFile })));

    [Fact]
    public async Task KeyFromFile_AuthorizesRobotSocket()
    {
        string file = Path.Combine(Path.GetTempPath(), $"robot-{Guid.NewGuid():N}.txt");
        await File.WriteAllTextAsync(file, "\n  khoa-tu-file  \n");
        await using var f = Factory(file);
        await using var c = await RobotTestClient.ConnectAsync(f, "khoa-tu-file");
        await c.SendJsonAsync("""{"type":"hello"}""");
    }

    [Fact]
    public async Task KeyFromFile_RejectsDefaultKey()
    {
        string file = Path.Combine(Path.GetTempPath(), $"robot-{Guid.NewGuid():N}.txt");
        await File.WriteAllTextAsync(file, "khoa-tu-file");
        await using var f = Factory(file);
        await Assert.ThrowsAnyAsync<Exception>(() => RobotTestClient.ConnectAsync(f, RobotTestClient.Key));
    }

    [Fact]
    public async Task MissingFile_KeepsAppsettingsDefault()
    {
        await using var f = Factory(Path.Combine(Path.GetTempPath(), $"no-robot-{Guid.NewGuid():N}.txt"));
        await using var c = await RobotTestClient.ConnectAsync(f);
        await c.SendJsonAsync("""{"type":"hello"}""");
    }

    [Fact]
    public async Task BlankFile_KeepsAppsettingsDefault()
    {
        string file = Path.Combine(Path.GetTempPath(), $"robot-{Guid.NewGuid():N}.txt");
        await File.WriteAllTextAsync(file, "   " + Environment.NewLine + "  ");
        await using var f = Factory(file);
        await using var c = await RobotTestClient.ConnectAsync(f);
        await c.SendJsonAsync("""{"type":"hello"}""");
    }

    [Fact]
    public void ResolveCredentials_ReportsWhetherKeyLoaded()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"rk-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "k.txt"), "  " + Environment.NewLine);
        Assert.False(new TranslatorProxy.Robots.RobotOptions { KeyFile = "k.txt" }.ResolveCredentials(dir));
        Assert.False(new TranslatorProxy.Robots.RobotOptions { KeyFile = "none.txt" }.ResolveCredentials(dir));
        File.WriteAllText(Path.Combine(dir, "k.txt"), "abc" + Environment.NewLine);
        var o = new TranslatorProxy.Robots.RobotOptions { KeyFile = "k.txt" };
        Assert.True(o.ResolveCredentials(dir));
        Assert.Equal("abc", o.Keys["robot-01"]);
    }

    [Fact]
    public void RequireFileKey_ThrowsOnlyInServiceModeWithoutKey()
    {
        Assert.Throws<InvalidOperationException>(() => TranslatorProxy.Robots.RobotOptions.RequireFileKey(true, false, "x"));
        TranslatorProxy.Robots.RobotOptions.RequireFileKey(true, true, "x");
        TranslatorProxy.Robots.RobotOptions.RequireFileKey(false, false, "x");
    }
}
