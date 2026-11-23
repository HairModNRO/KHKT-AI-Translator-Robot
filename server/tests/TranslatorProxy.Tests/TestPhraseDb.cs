using Microsoft.Data.Sqlite;
using TranslatorProxy.Pipeline.Offline;

namespace TranslatorProxy.Tests;

public static class TestPhraseDb
{
    public static string Create(params (string Vi, string En, double Weight)[] rows)
    {
        string path = Path.Combine(Path.GetTempPath(), $"phrases-{Guid.NewGuid():N}.db");
        using var db = new SqliteConnection($"Data Source={path};Pooling=False");
        db.Open();
        using (var schema = db.CreateCommand())
        {
            schema.CommandText = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "offline", "schema.sql"));
            schema.ExecuteNonQuery();
        }
        foreach (var (vi, en, weight) in rows)
        {
            using var cmd = db.CreateCommand();
            cmd.CommandText = "INSERT INTO phrases(vi, en, vi_norm, en_norm, source, weight) VALUES ($vi, $en, $vn, $enn, 'test', $w)";
            cmd.Parameters.AddWithValue("$vi", vi);
            cmd.Parameters.AddWithValue("$en", en);
            cmd.Parameters.AddWithValue("$vn", PhraseText.Normalize(vi));
            cmd.Parameters.AddWithValue("$enn", PhraseText.Normalize(en));
            cmd.Parameters.AddWithValue("$w", weight);
            cmd.ExecuteNonQuery();
        }
        using (var fts = db.CreateCommand())
        {
            fts.CommandText = "INSERT INTO phrases_fts(phrases_fts) VALUES('rebuild')";
            fts.ExecuteNonQuery();
        }
        return path;
    }
}
