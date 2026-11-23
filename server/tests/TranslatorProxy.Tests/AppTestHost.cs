using Microsoft.AspNetCore.Mvc.Testing;

namespace TranslatorProxy.Tests;

static class AppTestHost
{
    public const string Key = "test-app-key";

    public static WebApplicationFactory<Program> Factory(params (string Key, string Value)[] settings) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseSetting("App:Key", Key);
            b.UseSetting("Audio:TtsSpeed", "1");
            foreach (var (k, v) in settings) b.UseSetting(k, v);
        });

    public static HttpClient Client(WebApplicationFactory<Program> f, string? key = Key)
    {
        var c = f.CreateClient();
        if (key is not null) c.DefaultRequestHeaders.Add("X-App-Key", key);
        return c;
    }
}
