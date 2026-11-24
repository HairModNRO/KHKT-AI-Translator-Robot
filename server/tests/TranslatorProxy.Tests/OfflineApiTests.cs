using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace TranslatorProxy.Tests;

public class OfflineApiTests
{
    [Fact]
    public async Task Phrasebook_ReturnsFileBytes()
    {
        string path = Path.Combine(Path.GetTempPath(), $"pb-{Guid.NewGuid():N}.db");
        await File.WriteAllBytesAsync(path, [1, 2, 3, 4, 5]);
        await using var f = AppTestHost.Factory(("Offline:PhraseDb", path));
        var r = await AppTestHost.Client(f).GetAsync("/api/offline/phrasebook");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("application/octet-stream", r.Content.Headers.ContentType?.MediaType);
        Assert.Equal(new byte[] { 1, 2, 3, 4, 5 }, await r.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task Phrasebook_Missing_Returns404()
    {
        await using var f = AppTestHost.Factory(("Offline:PhraseDb", Path.Combine(Path.GetTempPath(), $"none-{Guid.NewGuid():N}.db")));
        var r = await AppTestHost.Client(f).GetAsync("/api/offline/phrasebook");
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        var body = await r.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("phrasebook_missing", body.GetProperty("error").GetString());
    }

    [Fact]
    public async Task Phrasebook_WithoutKey_Returns401()
    {
        await using var f = AppTestHost.Factory();
        var r = await AppTestHost.Client(f, key: null).GetAsync("/api/offline/phrasebook");
        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }
}
