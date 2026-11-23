using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;
using TranslatorProxy.Audio;

namespace TranslatorProxy.Pipeline.OpenRouter;

public sealed class OpenRouterHttpException(int status, string message) : InvalidOperationException(message)
{
    public int Status { get; } = status;
}

public sealed record ChatReply(string Content, double? Cost);

public sealed class OpenRouterClient(HttpClient http, IOptions<OpenRouterOptions> options)
{
    readonly OpenRouterOptions _o = options.Value;

    public async Task<ChatReply> ChatAsync(JsonObject body, CancellationToken ct)
    {
        using var cts = Timeout(ct, _o.ChatTimeoutSeconds);
        using var resp = await SendAsync("chat/completions", body, cts.Token);
        var root = JsonNode.Parse(await resp.Content.ReadAsStringAsync(cts.Token));
        if (root?["error"]?["message"]?.GetValue<string>() is { } error)
            throw new InvalidOperationException($"openrouter_error: {Trim(error)}");
        string content = root?["choices"]?[0]?["message"]?["content"]?.GetValue<string>()
                         ?? throw new InvalidOperationException("openrouter_no_content");
        double? cost = root?["usage"]?["cost"] is JsonValue v && v.TryGetValue<double>(out double c) ? c : null;
        return new ChatReply(content, cost);
    }

    public async Task<(short[] Pcm, int Rate)> SpeechAsync(string model, string text, string voice, CancellationToken ct)
    {
        var body = new JsonObject { ["model"] = model, ["input"] = text, ["voice"] = voice, ["response_format"] = "pcm" };
        if (_o.ProviderSort is { Length: > 0 } sort) body["provider"] = new JsonObject { ["sort"] = sort };
        using var cts = Timeout(ct, _o.TtsTimeoutSeconds);
        using var resp = await SendAsync("audio/speech", body, cts.Token);
        var type = resp.Content.Headers.ContentType;
        if (type?.MediaType is not { } media || !media.StartsWith("audio/", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"openrouter_tts_not_audio {type?.MediaType ?? "none"}");
        var bytes = await resp.Content.ReadAsByteArrayAsync(cts.Token);
        if (bytes.Length < 2) throw new InvalidOperationException($"openrouter_tts_no_audio {model}");
        return (Pcm.FromBytes(bytes.AsSpan(0, bytes.Length & ~1)), RateOf(type));
    }

    public static int RateOf(MediaTypeHeaderValue? type)
    {
        foreach (var p in type?.Parameters ?? [])
            if (p.Name.Equals("rate", StringComparison.OrdinalIgnoreCase) && int.TryParse(p.Value, out int r) && r > 0) return r;
        return 24000;
    }

    static CancellationTokenSource Timeout(CancellationToken ct, int seconds)
    {
        var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(seconds));
        return cts;
    }

    async Task<HttpResponseMessage> SendAsync(string path, JsonObject body, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{_o.BaseUrl.TrimEnd('/')}/{path}")
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, new MediaTypeHeaderValue("application/json")),
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _o.ApiKey);
        var resp = await http.SendAsync(req, HttpCompletionOption.ResponseContentRead, ct);
        if (resp.IsSuccessStatusCode) return resp;
        string json = await resp.Content.ReadAsStringAsync(ct);
        int status = (int)resp.StatusCode;
        resp.Dispose();
        throw new OpenRouterHttpException(status, $"openrouter_http {status}: {ErrorMessage(json)}");
    }

    static string ErrorMessage(string json)
    {
        try { return Trim(JsonNode.Parse(json)?["error"]?["message"]?.GetValue<string>() ?? json); }
        catch { return Trim(json); }
    }

    static string Trim(string s) => s.Length > 300 ? s[..300] : s;
}
