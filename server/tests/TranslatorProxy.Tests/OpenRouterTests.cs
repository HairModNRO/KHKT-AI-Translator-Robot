using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;
using TranslatorProxy.Audio;
using TranslatorProxy.Pipeline.OpenRouter;

namespace TranslatorProxy.Tests;

public class OpenRouterTests
{
    public sealed class Handler(Func<HttpRequestMessage, string, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public readonly List<(string Url, string? Auth, JsonNode? Body)> Seen = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            string body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            Seen.Add((request.RequestUri!.ToString(), request.Headers.Authorization?.ToString(), body.Length > 0 ? JsonNode.Parse(body) : null));
            return respond(request, body);
        }
    }

    public static OpenRouterOptions Opt() => new() { ApiKey = "test-key", BaseUrl = "http://or.test/api/v1" };

    public static HttpResponseMessage Json(string json, HttpStatusCode code = HttpStatusCode.OK) =>
        new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    public static HttpResponseMessage PcmResponse(short[] pcm, string contentType = "audio/pcm;rate=24000;channels=1")
    {
        var content = new ByteArrayContent(Pcm.ToBytes(pcm));
        content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
    }

    [Fact]
    public void Options_Defaults()
    {
        var o = new OpenRouterOptions();
        Assert.Equal((false, "../../secrets/openrouter.txt", "https://openrouter.ai/api/v1", "google/gemini-3.1-flash-lite", "minimal", "latency", "Kore", "Kore", 5, 12),
            (o.Enabled, o.KeyFile, o.BaseUrl, o.Model, o.ReasoningEffort, o.ProviderSort, o.VoiceVi, o.VoiceEn, o.ChatTimeoutSeconds, o.TtsTimeoutSeconds));
        Assert.Equal(new[] { "google/gemini-3.8-flash-lite-tts", "google/gemini-3.8-flash-tts" }, o.TtsModels);
    }

    [Fact]
    public void ResolveCredentials_ReadsKeyFile_MissingFails()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        File.WriteAllLines(Path.Combine(dir, "or.txt"), ["", "  sk-or-abc  "]);
        var o = new OpenRouterOptions { KeyFile = "or.txt" };
        Assert.True(o.ResolveCredentials(dir));
        Assert.Equal("sk-or-abc", o.ApiKey);
        Assert.False(new OpenRouterOptions { KeyFile = "khong-co.txt" }.ResolveCredentials(dir));
    }

    [Fact]
    public async Task Chat_PostsWithBearer_ReturnsContentAndCost()
    {
        var h = new Handler((_, _) => Json("""{"choices":[{"message":{"content":"{\"lang\":\"vi\"}"}}],"usage":{"cost":0.00015}}"""));
        var client = new OpenRouterClient(new HttpClient(h), Options.Create(Opt()));
        var reply = await client.ChatAsync(new JsonObject { ["model"] = "m" }, default);
        Assert.Equal(new ChatReply("""{"lang":"vi"}""", 0.00015), reply);
        Assert.Equal("http://or.test/api/v1/chat/completions", h.Seen[0].Url);
        Assert.Equal("Bearer test-key", h.Seen[0].Auth);
        Assert.Equal("m", h.Seen[0].Body!["model"]!.GetValue<string>());
    }

    [Fact]
    public async Task Chat_ErrorStatus_ThrowsHttpExceptionWithStatus()
    {
        var c429 = new OpenRouterClient(new HttpClient(new Handler((_, _) => Json("""{"error":{"message":"rate limited"}}""", HttpStatusCode.TooManyRequests))), Options.Create(Opt()));
        var e1 = await Assert.ThrowsAsync<OpenRouterHttpException>(() => c429.ChatAsync(new JsonObject(), default));
        Assert.Equal(429, e1.Status);
        Assert.Contains("429", e1.Message);
        Assert.Contains("rate limited", e1.Message);
        var c402 = new OpenRouterClient(new HttpClient(new Handler((_, _) => Json("""{"error":{"message":"no credits"}}""", HttpStatusCode.PaymentRequired))), Options.Create(Opt()));
        Assert.Equal(402, (await Assert.ThrowsAsync<OpenRouterHttpException>(() => c402.ChatAsync(new JsonObject(), default))).Status);
        var c500 = new OpenRouterClient(new HttpClient(new Handler((_, _) => Json("""{"error":{"message":"boom"}}""", HttpStatusCode.InternalServerError))), Options.Create(Opt()));
        var e3 = await Assert.ThrowsAsync<OpenRouterHttpException>(() => c500.ChatAsync(new JsonObject(), default));
        Assert.Equal(500, e3.Status);
        Assert.StartsWith("openrouter_http 500", e3.Message);
    }

    [Fact]
    public async Task Chat_ErrorInsideOkBody_Throws()
    {
        var c = new OpenRouterClient(new HttpClient(new Handler((_, _) => Json("""{"error":{"message":"upstream failed"}}"""))), Options.Create(Opt()));
        var e = await Assert.ThrowsAsync<InvalidOperationException>(() => c.ChatAsync(new JsonObject(), default));
        Assert.Contains("upstream failed", e.Message);
    }

    [Fact]
    public async Task Speech_PostsPcmRequest_ReturnsSamplesAndRate()
    {
        short[] pcm = [1, -2, 300];
        var h = new Handler((_, _) => PcmResponse(pcm));
        var client = new OpenRouterClient(new HttpClient(h), Options.Create(Opt()));
        var (got, rate) = await client.SpeechAsync("tts-model", "Hello", "Kore", default);
        Assert.Equal(pcm, got);
        Assert.Equal(24000, rate);
        var body = h.Seen[0].Body!;
        Assert.Equal("http://or.test/api/v1/audio/speech", h.Seen[0].Url);
        Assert.Equal(("tts-model", "Hello", "Kore", "pcm", "latency"),
            (body["model"]!.GetValue<string>(), body["input"]!.GetValue<string>(), body["voice"]!.GetValue<string>(),
             body["response_format"]!.GetValue<string>(), body["provider"]!["sort"]!.GetValue<string>()));
    }

    [Fact]
    public async Task Speech_NonAudio200_Throws()
    {
        var client = new OpenRouterClient(new HttpClient(new Handler((_, _) => Json("""{"ok":true}"""))), Options.Create(Opt()));
        var e = await Assert.ThrowsAsync<InvalidOperationException>(() => client.SpeechAsync("tts-model", "Hello", "Kore", default));
        Assert.Equal("openrouter_tts_not_audio application/json", e.Message);
    }

    [Theory]
    [InlineData("audio/pcm;rate=22050;channels=1", 22050)]
    [InlineData("audio/pcm", 24000)]
    public void RateOf_ParsesContentType(string type, int rate) =>
        Assert.Equal(rate, OpenRouterClient.RateOf(MediaTypeHeaderValue.Parse(type)));

    [Fact]
    public async Task ChatTimeout_CancelsSlowChat()
    {
        var o = Opt();
        o.ChatTimeoutSeconds = 1;
        o.TtsTimeoutSeconds = 60;
        var client = new OpenRouterClient(new HttpClient(new SlowHandler()), Options.Create(o));
        var sw = System.Diagnostics.Stopwatch.StartNew();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.ChatAsync(new JsonObject(), default));
        Assert.InRange(sw.Elapsed.TotalSeconds, 0.5, 10);
    }

    [Fact]
    public async Task TtsTimeout_CancelsSlowSpeech()
    {
        var o = Opt();
        o.ChatTimeoutSeconds = 60;
        o.TtsTimeoutSeconds = 1;
        var client = new OpenRouterClient(new HttpClient(new SlowHandler()), Options.Create(o));
        var sw = System.Diagnostics.Stopwatch.StartNew();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.SpeechAsync("m", "Hi", "Kore", default));
        Assert.InRange(sw.Elapsed.TotalSeconds, 0.5, 10);
    }

    public sealed class SlowHandler : HttpMessageHandler
    {
        public int Calls;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            await Task.Delay(Timeout.Infinite, ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }
}
