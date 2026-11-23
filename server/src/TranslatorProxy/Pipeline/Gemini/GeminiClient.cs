using System.Net;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;

namespace TranslatorProxy.Pipeline.Gemini;

public sealed class GeminiQuotaException(string message) : InvalidOperationException(message);

public sealed class GeminiClient(HttpClient http, IOptions<GeminiOptions> options)
{
    readonly GeminiOptions _o = options.Value;

    public async Task<JsonNode> GenerateAsync(string model, JsonObject body, CancellationToken ct)
    {
        using var cts = Timeout(ct);
        using var resp = await SendAsync($"{model}:generateContent", body, HttpCompletionOption.ResponseContentRead, cts.Token);
        return FirstPart(await resp.Content.ReadAsStringAsync(cts.Token));
    }

    public async IAsyncEnumerable<JsonNode> StreamAsync(string model, JsonObject body, [EnumeratorCancellation] CancellationToken ct)
    {
        using var cts = Timeout(ct);
        using var resp = await SendAsync($"{model}:streamGenerateContent?alt=sse", body, HttpCompletionOption.ResponseHeadersRead, cts.Token);
        using var reader = new StreamReader(await resp.Content.ReadAsStreamAsync(cts.Token));
        while (await reader.ReadLineAsync(cts.Token) is { } line)
        {
            if (!line.StartsWith("data:")) continue;
            var part = JsonNode.Parse(line[5..])?["candidates"]?[0]?["content"]?["parts"]?[0];
            if (part is not null) yield return part;
        }
    }

    CancellationTokenSource Timeout(CancellationToken ct)
    {
        var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(_o.TimeoutSeconds));
        return cts;
    }

    async Task<HttpResponseMessage> SendAsync(string path, JsonObject body, HttpCompletionOption mode, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{_o.BaseUrl}/models/{path}")
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, new MediaTypeHeaderValue("application/json")),
        };
        req.Headers.Add("x-goog-api-key", _o.ApiKey);
        var resp = await http.SendAsync(req, mode, ct);
        if (resp.IsSuccessStatusCode) return resp;
        string json = await resp.Content.ReadAsStringAsync(ct);
        var status = resp.StatusCode;
        resp.Dispose();
        string msg = $"gemini_http {(int)status}: {ErrorMessage(json)}";
        throw status == HttpStatusCode.TooManyRequests ? new GeminiQuotaException(msg) : new InvalidOperationException(msg);
    }

    public static JsonNode FirstPart(string json)
    {
        var root = JsonNode.Parse(json);
        var part = root?["candidates"]?[0]?["content"]?["parts"]?[0];
        if (part is null)
        {
            string why = root?["candidates"]?[0]?["finishReason"]?.GetValue<string>()
                         ?? root?["promptFeedback"]?["blockReason"]?.GetValue<string>() ?? "empty";
            throw new InvalidOperationException($"gemini_no_content {why}");
        }
        return part;
    }

    static string ErrorMessage(string json)
    {
        try
        {
            var m = JsonNode.Parse(json)?["error"]?["message"]?.GetValue<string>() ?? json;
            return m.Length > 300 ? m[..300] : m;
        }
        catch { return json.Length > 300 ? json[..300] : json; }
    }
}
