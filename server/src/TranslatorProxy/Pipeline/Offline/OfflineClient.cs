using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;
using TranslatorProxy.Audio;

namespace TranslatorProxy.Pipeline.Offline;

public interface IOfflineSpeech
{
    Task<SttResult> TranscribeAsync(short[] pcm, string? lang, CancellationToken ct);
    Task<string> TranslateAsync(string text, string from, string to, CancellationToken ct);
    Task<short[]> SynthesizeAsync(string text, string lang, CancellationToken ct);
}

public sealed class OfflineClient(HttpClient http, IOptions<OfflineOptions> options) : IOfflineSpeech
{
    readonly Uri _base = new(options.Value.BaseUrl.TrimEnd('/') + "/");

    public async Task<SttResult> TranscribeAsync(short[] pcm, string? lang, CancellationToken ct)
    {
        using var content = new ByteArrayContent(WavFile.ToBytes(pcm));
        content.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        string query = lang is "vi" or "en" ? $"?lang={lang}" : "";
        using var resp = await http.PostAsync(new Uri(_base, "stt" + query), content, ct);
        resp.EnsureSuccessStatusCode();
        var j = JsonNode.Parse(await resp.Content.ReadAsStringAsync(ct))!;
        return new SttResult(j["text"]?.GetValue<string>() ?? "", j["lang"]?.GetValue<string>() ?? lang ?? "vi");
    }

    public async Task<string> TranslateAsync(string text, string from, string to, CancellationToken ct)
    {
        using var resp = await http.PostAsJsonAsync(new Uri(_base, "translate"), new { text, src = from, tgt = to }, ct);
        resp.EnsureSuccessStatusCode();
        var j = JsonNode.Parse(await resp.Content.ReadAsStringAsync(ct))!;
        return j["text"]?.GetValue<string>() ?? "";
    }

    public async Task<short[]> SynthesizeAsync(string text, string lang, CancellationToken ct)
    {
        using var resp = await http.PostAsJsonAsync(new Uri(_base, "tts"), new { text, lang }, ct);
        resp.EnsureSuccessStatusCode();
        var bytes = await resp.Content.ReadAsByteArrayAsync(ct);
        if (!WavFile.TryParse(bytes, out var pcm, out int rate)) throw new InvalidOperationException("offline_tts_bad_wav");
        return Dsp.Resample(pcm, rate, Pcm.SampleRate);
    }
}
