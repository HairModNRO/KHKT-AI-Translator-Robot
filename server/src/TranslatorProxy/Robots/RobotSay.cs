using TranslatorProxy.Audio;
using TranslatorProxy.History;
using TranslatorProxy.Pipeline;

namespace TranslatorProxy.Robots;

public static class RobotSay
{
    public const int MaxSayChars = 500;

    public static async Task<IResult> SayAsync(string robotId, string? text, string? lang, RobotSocketHandler robots,
        ITextToSpeech tts, TtsCache? cache, ILogger log, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(text)) return Results.BadRequest(new { error = "text_empty" });
        if (text.Length > MaxSayChars) return Results.BadRequest(new { error = "text_too_long" });
        var session = robots.Find(robotId);
        if (session is null) return Results.NotFound(new { error = "robot_offline" });

        string l = lang == "vi" ? "vi" : "en";
        var audio = cache?.TryGet(text, l);
        if (audio is null)
        {
            audio = await tts.SynthesizeAsync(text, l, ct);
            cache?.Put(text, l, audio);
        }
        if (audio.SampleRate != Pcm.SampleRate) return Results.Problem($"tts_rate_{audio.SampleRate}");
        var pcm = SpeakerConditioner.Process(audio.Pcm);
        if (!session.TrySay(pcm)) return Results.Conflict(new { error = "busy" });
        log.LogInformation("Phat thu {Ms} ms: {Lang} \"{Text}\"", Pcm.DurationMs(pcm.Length), l, text);
        return Results.Json(new { ok = true, ms = Pcm.DurationMs(pcm.Length) });
    }
}
