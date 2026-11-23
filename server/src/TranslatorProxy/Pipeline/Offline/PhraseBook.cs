using System.Text;
using Microsoft.Data.Sqlite;

namespace TranslatorProxy.Pipeline.Offline;

public sealed record PhraseMatch(string Source, string Translation, double Score);

public interface IPhraseBook
{
    PhraseMatch? Find(string text, string lang);
}

public sealed class EmptyPhraseBook : IPhraseBook
{
    public PhraseMatch? Find(string text, string lang) => null;
}

public sealed class PhraseBook : IPhraseBook, IDisposable
{
    readonly SqliteConnection _db;
    readonly double _threshold;
    readonly Lock _lock = new();

    public PhraseBook(string path, double threshold)
    {
        _db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        }.ToString());
        try
        {
            _db.Open();
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "SELECT 1 FROM phrases LIMIT 1";
            cmd.ExecuteScalar();
            cmd.CommandText = "SELECT 1 FROM phrases_fts LIMIT 1";
            cmd.ExecuteScalar();
        }
        catch
        {
            _db.Dispose();
            throw;
        }
        _threshold = threshold;
    }

    public int Count
    {
        get
        {
            lock (_lock)
            {
                using var cmd = _db.CreateCommand();
                cmd.CommandText = "SELECT COUNT(*) FROM phrases";
                return Convert.ToInt32(cmd.ExecuteScalar());
            }
        }
    }

    public PhraseMatch? Find(string text, string lang)
    {
        string norm = PhraseText.Normalize(text);
        if (norm.Length == 0) return null;
        string src = lang == "en" ? "en" : "vi", dst = src == "en" ? "vi" : "en";
        lock (_lock)
        {
            using (var exact = _db.CreateCommand())
            {
                exact.CommandText = $"SELECT {src}, {dst} FROM phrases WHERE {src}_norm = $n ORDER BY weight DESC LIMIT 1";
                exact.Parameters.AddWithValue("$n", norm);
                using var r = exact.ExecuteReader();
                if (r.Read()) return new PhraseMatch(r.GetString(0), r.GetString(1), 1.0);
            }
            var terms = norm.Split(' ').Where(w => w.Length >= 3).Distinct().Select(w => $"{src}_norm : \"{w}\"").ToArray();
            if (terms.Length == 0) return null;
            using var fuzzy = _db.CreateCommand();
            fuzzy.CommandText =
                $"SELECT p.{src}_norm, p.{src}, p.{dst} FROM phrases_fts JOIN phrases p ON p.id = phrases_fts.rowid " +
                "WHERE phrases_fts MATCH $q ORDER BY phrases_fts.rank LIMIT 50";
            fuzzy.Parameters.AddWithValue("$q", string.Join(" OR ", terms));
            var queryNumbers = NumberTokens(norm);
            PhraseMatch? best = null;
            using var c = fuzzy.ExecuteReader();
            while (c.Read())
            {
                string candNorm = c.GetString(0);
                if (!NumberTokens(candNorm).SequenceEqual(queryNumbers)) continue;
                double s = PhraseText.Similarity(norm, candNorm);
                if (s >= _threshold && (best is null || s > best.Score)) best = new PhraseMatch(c.GetString(1), c.GetString(2), s);
            }
            return best;
        }
    }

    static readonly HashSet<string> NumberWords = new(StringComparer.Ordinal)
    {
        "không", "một", "mốt", "hai", "ba", "bốn", "tư", "năm", "lăm", "nhăm", "sáu", "bảy", "tám", "chín",
        "mười", "mươi", "trăm", "nghìn", "ngàn", "triệu", "tỷ", "tỉ", "linh", "lẻ", "rưỡi",
        "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve",
        "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen", "twenty", "thirty",
        "forty", "fifty", "sixty", "seventy", "eighty", "ninety", "hundred", "thousand", "million", "billion", "half",
    };

    static string[] NumberTokens(string norm) =>
        norm.Split(' ').Where(t => NumberWords.Contains(t) || t.EnumerateRunes().Any(Rune.IsNumber)).ToArray();

    public void Dispose() => _db.Dispose();
}
