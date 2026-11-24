using Microsoft.Extensions.Options;
using TranslatorProxy.History;
using TranslatorProxy.Pipeline;
using TranslatorProxy.Robots;

namespace TranslatorProxy.Dashboard;

public sealed record SettingsRequest(int? Volume, string? Direction, string? Target, string? PairA, string? PairB);

public sealed record SayRequest(string? Text, string? Lang);

public static class RobotsApi
{
    public static void Map(WebApplication app)
    {
        app.MapGet("/api/robots/{id}", async (string id, AppEvents events, IRobotStore store, IOptions<RobotOptions> options) =>
        {
            if (!options.Value.Keys.ContainsKey(id)) return Results.NotFound(new { error = "robot_unknown" });
            var status = events.Status(id);
            var settings = (await store.GetSettingsAsync(id)).Clamp(options.Value.MaxVolume);
            return Results.Json(new
            {
                id,
                online = status.Online,
                state = status.State,
                volume = settings.Volume,
                direction = settings.Direction,
                target = settings.Target,
                pairA = settings.PairA,
                pairB = settings.PairB,
                fw = status.Fw,
                boot = status.Boot,
            });
        });

        app.MapPut("/api/robots/{id}/settings", async (string id, SettingsRequest req, IRobotStore store, IOptions<RobotOptions> options) =>
        {
            if (!options.Value.Keys.ContainsKey(id)) return Results.NotFound(new { error = "robot_unknown" });
            if (req.Volume is { } v && (v < 0 || v > 100)) return Results.BadRequest(new { error = "volume_invalid" });
            string? direction = req.Direction is null ? null : RobotSettings.NormalizeDirection(req.Direction);
            if (req.Direction is not null && direction is null) return Results.BadRequest(new { error = "direction_invalid" });
            if (req.Target is { } t && !Languages.IsGuest(t)) return Results.BadRequest(new { error = "target_invalid" });
            var current = (await store.GetSettingsAsync(id)).Clamp(100);
            string pairA = req.PairA ?? current.PairA;
            string pairB = req.PairB ?? current.PairB;
            if ((req.PairA is not null || req.PairB is not null) && !RobotSettings.IsPair(pairA, pairB))
                return Results.BadRequest(new { error = "pair_invalid" });
            var next = current with
            {
                Volume = req.Volume ?? current.Volume,
                Direction = direction ?? current.Direction,
                Target = req.Target ?? (req.Direction == "vi-en" ? "en" : current.Target),
                PairA = pairA,
                PairB = pairB,
            };
            await store.UpdateSettingsAsync(id, next);
            var shown = next.Clamp(options.Value.MaxVolume);
            return Results.Json(new
            {
                volume = shown.Volume,
                direction = shown.Direction,
                target = shown.Target,
                pairA = shown.PairA,
                pairB = shown.PairB,
            });
        });

        app.MapPost("/api/robots/{id}/say", (string id, SayRequest req, RobotSocketHandler robots, ITextToSpeech tts,
                IServiceProvider sp, ILogger<SayRequest> log, CancellationToken ct) =>
            RobotSay.SayAsync(id, req.Text, req.Lang, robots, tts, sp.GetService<TtsCache>(), log, ct));

        app.MapPost("/api/robots/{id}/text", (string id, TextRequest req, RobotSocketHandler robots, IRobotStore store,
                IOptions<RobotOptions> options, ITextInterpreter interpreter, ITextToSpeech tts, ConversationContext context,
                AppEvents events, IServiceProvider sp, ILogger<TextRequest> log, CancellationToken ct) =>
            RobotText.SpeakAsync(id, req.Text, robots, store, options.Value, interpreter, tts, context, events,
                sp.GetService<HistoryDb>(), sp.GetService<TtsCache>(), log, ct));
    }
}
