using System.Diagnostics;
using TranslatorProxy.Audio;
using TranslatorProxy.Dashboard;
using TranslatorProxy.History;
using TranslatorProxy.Pipeline;

namespace TranslatorProxy.Robots;

public sealed record TextRequest(string? Text);

public static class RobotText
{
    public static async Task<IResult> SpeakAsync(string robotId, string? raw, RobotSocketHandler robots, IRobotStore store,
        RobotOptions options, ITextInterpreter interpreter, ITextToSpeech tts, ConversationContext context, AppEvents events,
        HistoryDb? history, TtsCache? cache, ILogger log, CancellationToken ct)
    {
        string text = raw?.Trim() ?? "";
        if (text.Length == 0 || text.Length > RobotSay.MaxSayChars) return Results.BadRequest(new { error = "text_invalid" });
        if (!options.Keys.ContainsKey(robotId)) return Results.NotFound(new { error = "robot_unknown" });
        var session = robots.Find(robotId);
        if (session is null) return Offline("robot_offline");
        if (!session.IsIdle) return Results.Conflict(new { error = "busy" });

        var settings = (await store.GetSettingsAsync(robotId)).Clamp(options.MaxVolume);
        var sw = Stopwatch.StartNew();
        string lang, target, translated;
        int mtMs;
        TtsAudio audio;
        try
        {
            var r = await interpreter.InterpretAsync(text, settings, context.Recent(robotId), ct);
            lang = Languages.Code(r.Lang);
            target = settings.Destination(lang);
            translated = r.Translation;
            if (translated.Length == 0) return Offline("empty_translation");
            mtMs = (int)sw.ElapsedMilliseconds;
            sw.Restart();
            var cached = cache?.TryGet(translated, target);
            audio = cached ?? await tts.SynthesizeAsync(translated, target, ct);
            if (cached is null) cache?.Put(translated, target, audio);
        }
        catch (NotSupportedException ex)
        {
            return Results.Json(new { error = "lang_unsupported", message = ex.Message }, statusCode: StatusCodes.Status400BadRequest);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            log.LogWarning("Dich chu loi: {Message}", ex.Message);
            return Offline(ex.Message);
        }
        if (audio.SampleRate != Pcm.SampleRate) return Results.Problem($"tts_rate_{audio.SampleRate}");
        var pcm = SpeakerConditioner.Process(audio.Pcm);
        if (!session.TrySay(pcm)) return Results.Conflict(new { error = "busy" });

        var at = DateTimeOffset.UtcNow;
        context.Append(robotId, new ContextTurn(lang, text, target, translated));
        try
        {
            history?.Add(new HistoryEntry(robotId, session.Boot, at, lang, text, target, translated, "text", 0));
        }
        catch (Exception ex) { log.LogWarning("Ghi lich su loi: {Message}", ex.Message); }
        events.Utterance(robotId, new PipelineResult(lang, target, text, translated, pcm, [],
            new AudioStats(0, 0, 0, 0, 0, 0, 0, false), new StageTimes(0, 0, mtMs, (int)sw.ElapsedMilliseconds), "text"), 0, at);
        log.LogInformation("Dich chu {Lang}->{Target}: \"{Text}\" -> \"{Translated}\"", lang, target, text, translated);
        return Results.Json(new { sourceLang = lang, text, targetLang = target, translation = translated });
    }

    static IResult Offline(string message) =>
        Results.Json(new { error = "offline", message }, statusCode: StatusCodes.Status503ServiceUnavailable);
}
