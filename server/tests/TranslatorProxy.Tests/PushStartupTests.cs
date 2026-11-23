using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using TranslatorProxy.Notify;

namespace TranslatorProxy.Tests;

public class PushStartupTests
{
    static WebApplicationFactory<Program> App(params (string Key, string Value)[] settings) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            foreach (var (k, v) in settings) b.UseSetting(k, v);
        });

    [Fact]
    public async Task FirebaseDisabled_UsesNullNotifier()
    {
        await using var f = App();
        Assert.IsType<NullNotifier>(f.Services.GetRequiredService<INotifier>());
    }

    [Fact]
    public void FirebaseEnabledWithoutFile_FailsStartup()
    {
        using var f = App(("Firebase:Enabled", "true"), ("Firebase:CredentialsFile", "khong-co-firebase.json"));
        var ex = Assert.ThrowsAny<Exception>(() => f.Services);
        Assert.Contains("khong-co-firebase.json", ex.ToString());
    }

    [Fact]
    public void FirebaseEnabledWithInvalidFile_FailsStartupNamingFile()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "{\"type\":\"nope\"}");
            using var f = App(("Firebase:Enabled", "true"), ("Firebase:CredentialsFile", path));
            var ex = Assert.ThrowsAny<Exception>(() => f.Services);
            Assert.Contains(Path.GetFileName(path), ex.ToString());
        }
        finally { File.Delete(path); }
    }
}
