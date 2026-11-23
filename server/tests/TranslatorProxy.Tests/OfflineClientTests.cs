using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using TranslatorProxy.Audio;
using TranslatorProxy.Pipeline;
using TranslatorProxy.Pipeline.Offline;

namespace TranslatorProxy.Tests;

public class OfflineClientTests
{
    sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        public readonly List<(string Url, string? ContentType, byte[] Body)> Seen = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? [] : await request.Content.ReadAsByteArrayAsync(ct);
            Seen.Add((request.RequestUri!.ToString(), request.Content?.Headers.ContentType?.MediaType, body));
            return await respond(request);
        }
    }

    static (OfflineClient, Handler) Client(Func<HttpRequestMessage, HttpResponseMessage> respond)
    {
        var h = new Handler(r => Task.FromResult(respond(r)));
        var o = Options.Create(new OfflineOptions { BaseUrl = "http://side:8100/" });
        return (new OfflineClient(new HttpClient(h), o), h);
    }

    static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    [Fact]
    public void Options_Defaults()
    {
        var o = new OfflineOptions();
        Assert.Equal((false, "http://127.0.0.1:8100", "C:/models/phrasebook.db", 0.90, 8.0, 15.0, 30.0, 60, 1.5),
            (o.Enabled, o.BaseUrl, o.PhraseDb, o.MatchThreshold, o.GeminiTimeoutSeconds, o.GeminiTtsTimeoutSeconds, o.RetryOnlineSeconds, o.TimeoutSeconds, o.WhisperGraceSeconds));
    }

    [Fact]
    public async Task Transcribe_PostsWav_WithLangHint()
    {
        var (c, h) = Client(_ => Json("""{"lang":"en","text":"hello"}"""));
        var r = await c.TranscribeAsync(new short[1600], "en", default);
        Assert.Equal(new SttResult("hello", "en"), r);
        var (url, type, body) = Assert.Single(h.Seen);
        Assert.Equal("http://side:8100/stt?lang=en", url);
        Assert.Equal("audio/wav", type);
        Assert.True(WavFile.TryParse(body, out var pcm, out int rate));
        Assert.Equal((1600, 16000), (pcm.Length, rate));
    }

    [Fact]
    public async Task Transcribe_NoHint_WhenAuto()
    {
        var (c, h) = Client(_ => Json("""{"lang":"vi","text":"xin chào"}"""));
        Assert.Equal(new SttResult("xin chào", "vi"), await c.TranscribeAsync(new short[10], null, default));
        Assert.Equal("http://side:8100/stt", h.Seen[0].Url);
    }

    [Fact]
    public async Task Translate_PostsJson()
    {
        var (c, h) = Client(_ => Json("""{"text":"Hello"}"""));
        Assert.Equal("Hello", await c.TranslateAsync("Xin chào", "vi", "en", default));
        var sent = JsonDocument.Parse(h.Seen[0].Body).RootElement;
        Assert.Equal(("Xin chào", "vi", "en"), (sent.GetProperty("text").GetString(), sent.GetProperty("src").GetString(), sent.GetProperty("tgt").GetString()));
        Assert.Equal("http://side:8100/translate", h.Seen[0].Url);
    }

    [Fact]
    public async Task Synthesize_ResamplesTo16k()
    {
        var wav = WavFile.ToBytes(new short[22050], 22050);
        var (c, h) = Client(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(wav) });
        var pcm = await c.SynthesizeAsync("hello", "en", default);
        Assert.InRange(pcm.Length, 15990, 16010);
        Assert.Equal("http://side:8100/tts", h.Seen[0].Url);
    }

    [Fact]
    public async Task HttpError_Throws()
    {
        var (c, _) = Client(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        await Assert.ThrowsAsync<HttpRequestException>(() => c.TranslateAsync("a", "vi", "en", default));
    }
}
