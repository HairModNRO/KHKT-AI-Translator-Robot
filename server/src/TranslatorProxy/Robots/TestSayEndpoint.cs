using System.Net;
using TranslatorProxy.Audio;
using TranslatorProxy.History;
using TranslatorProxy.Pipeline;

namespace TranslatorProxy.Robots;

public sealed record TestSayRequest(string Text, string? Lang, string? Robot);

public static class TestSayEndpoint
{
    public static void Map(WebApplication app) =>
        app.MapPost("/test/say", async (HttpContext ctx, TestSayRequest req, RobotSocketHandler robots, ITextToSpeech tts,
            IServiceProvider sp, ILogger<TestSayRequest> log) =>
        {
            var ip = ctx.Connection.RemoteIpAddress;
            if (ip is not null && !IPAddress.IsLoopback(ip)) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (string.IsNullOrWhiteSpace(req.Text)) return Results.BadRequest(new { error = "text_empty" });
            var session = robots.Find(req.Robot ?? "robot-01");
            if (session is null) return Results.NotFound(new { error = "robot_offline" });

            string lang = req.Lang == "vi" ? "vi" : "en";
            var cache = sp.GetService<TtsCache>();
            var audio = cache?.TryGet(req.Text, lang);
            if (audio is null)
            {
                audio = await tts.SynthesizeAsync(req.Text, lang, ctx.RequestAborted);
                cache?.Put(req.Text, lang, audio);
            }
            if (audio.SampleRate != Pcm.SampleRate) return Results.Problem($"tts_rate_{audio.SampleRate}");
            var pcm = SpeakerConditioner.Process(audio.Pcm);
            if (!session.TrySay(pcm)) return Results.Conflict(new { error = "busy" });
            log.LogInformation("Phat thu {Ms} ms: {Lang} \"{Text}\"", Pcm.DurationMs(pcm.Length), lang, req.Text);
            return Results.Json(new { ok = true, ms = Pcm.DurationMs(pcm.Length) });
        });
}
