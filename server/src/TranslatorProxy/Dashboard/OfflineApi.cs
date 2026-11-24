namespace TranslatorProxy.Dashboard;

public static class OfflineApi
{
    public static void Map(WebApplication app, string phraseDb) =>
        app.MapGet("/api/offline/phrasebook", () => File.Exists(phraseDb)
            ? Results.File(phraseDb, "application/octet-stream", "phrasebook.db", enableRangeProcessing: true)
            : Results.NotFound(new { error = "phrasebook_missing" }));
}
