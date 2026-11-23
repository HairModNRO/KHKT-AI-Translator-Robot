using TranslatorProxy.Audio;
using TranslatorProxy.History;

namespace TranslatorProxy.Dashboard;

public static class HistoryApi
{
    public const int DefaultLimit = 30;
    public const int MaxLimit = 100;
    public const int MaxQueryChars = 200;

    public static void Map(WebApplication app)
    {
        app.MapGet("/api/history", (string? robot, string? q, long? before, int? limit, IServiceProvider sp) =>
        {
            var db = sp.GetService<HistoryDb>();
            if (db is null) return Disabled();
            if (q is not null && q.Length > MaxQueryChars) return Results.BadRequest(new { error = "query_too_long" });
            int n = Math.Clamp(limit ?? DefaultLimit, 1, MaxLimit);
            var rows = db.Query(robot, q, before, n);
            long? next = rows.Count == n ? rows[^1].Id : null;
            return Results.Json(new { items = rows.Select(Item), next });
        });

        app.MapGet("/api/history/{id:long}/audio", (long id, IServiceProvider sp) =>
        {
            var db = sp.GetService<HistoryDb>();
            if (db is null) return Disabled();
            var row = db.Get(id);
            if (row is null) return Results.NotFound(new { error = "not_found" });
            var audio = sp.GetService<TtsCache>()?.TryGet(row.TranslatedText, row.TargetLang);
            if (audio is null) return Results.NotFound(new { error = "audio_not_cached" });
            return Results.File(WavFile.ToBytes(audio.Pcm), "audio/wav");
        });
    }

    static object Item(HistoryRow r) => new
    {
        id = r.Id,
        robot = r.RobotId,
        boot = r.Boot,
        at = r.At,
        srcLang = r.SourceLang,
        srcText = r.SourceText,
        tgtLang = r.TargetLang,
        tgtText = r.TranslatedText,
        route = r.Route,
        audioMs = r.AudioMs,
    };

    static IResult Disabled() =>
        Results.Json(new { error = "history_disabled" }, statusCode: StatusCodes.Status503ServiceUnavailable);
}
