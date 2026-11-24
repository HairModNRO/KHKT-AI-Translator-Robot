using System.Globalization;
using System.Text;
using System.Threading.Channels;
using Microsoft.Data.Sqlite;
using TranslatorProxy.Audio;
using TranslatorProxy.Pipeline.Offline;
using TranslatorProxy.Robots;

namespace TranslatorProxy.History;

public sealed record HistoryEntry(string RobotId, string? Boot, DateTimeOffset At, string SourceLang, string SourceText,
    string TargetLang, string TranslatedText, string Route, int AudioMs);

public sealed record HistoryRow(long Id, string RobotId, string? Boot, DateTimeOffset At, string SourceLang, string SourceText,
    string TargetLang, string TranslatedText, string Route, int AudioMs);

public sealed class HistoryDb : IAsyncDisposable
{
    const string Schema = """
        PRAGMA journal_mode=WAL;
        CREATE TABLE IF NOT EXISTS utterances (
          id INTEGER PRIMARY KEY, robot_id TEXT NOT NULL, boot TEXT, at TEXT NOT NULL,
          src_lang TEXT NOT NULL, src_text TEXT NOT NULL, tgt_lang TEXT NOT NULL, tgt_text TEXT NOT NULL,
          route TEXT NOT NULL, audio_ms INTEGER NOT NULL);
        CREATE TABLE IF NOT EXISTS phrases (
          id INTEGER PRIMARY KEY, vi TEXT NOT NULL, en TEXT NOT NULL, vi_norm TEXT NOT NULL, en_norm TEXT NOT NULL,
          source TEXT NOT NULL, weight REAL NOT NULL);
        CREATE INDEX IF NOT EXISTS phrases_vi_norm ON phrases(vi_norm);
        CREATE INDEX IF NOT EXISTS phrases_en_norm ON phrases(en_norm);
        CREATE VIRTUAL TABLE IF NOT EXISTS phrases_fts USING fts5(vi_norm, en_norm, content='phrases', content_rowid='id', tokenize='trigram');
        CREATE TRIGGER IF NOT EXISTS phrases_ai AFTER INSERT ON phrases BEGIN
          INSERT INTO phrases_fts(rowid, vi_norm, en_norm) VALUES (new.id, new.vi_norm, new.en_norm); END;
        CREATE TRIGGER IF NOT EXISTS phrases_ad AFTER DELETE ON phrases BEGIN
          INSERT INTO phrases_fts(phrases_fts, rowid, vi_norm, en_norm) VALUES ('delete', old.id, old.vi_norm, old.en_norm); END;
        CREATE TRIGGER IF NOT EXISTS phrases_au AFTER UPDATE ON phrases BEGIN
          INSERT INTO phrases_fts(phrases_fts, rowid, vi_norm, en_norm) VALUES ('delete', old.id, old.vi_norm, old.en_norm);
          INSERT INTO phrases_fts(rowid, vi_norm, en_norm) VALUES (new.id, new.vi_norm, new.en_norm); END;
        CREATE TABLE IF NOT EXISTS tts_cache (
          text TEXT NOT NULL, lang TEXT NOT NULL, voice TEXT NOT NULL, samples INTEGER NOT NULL, adpcm BLOB NOT NULL,
          created TEXT NOT NULL, hits INTEGER NOT NULL DEFAULT 0, PRIMARY KEY (text, lang, voice));
        """;

    readonly SqliteConnection _read;
    readonly Lock _readLock = new();
    readonly Channel<Action<SqliteConnection>> _writes =
        Channel.CreateUnbounded<Action<SqliteConnection>>(new UnboundedChannelOptions { SingleReader = true });
    readonly Task _writer;
    readonly ILogger _log;

    public string Path { get; }

    public HistoryDb(string path, ILogger log)
    {
        _log = log;
        Path = System.IO.Path.GetFullPath(path);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        string cs = new SqliteConnectionStringBuilder { DataSource = Path, Pooling = false }.ToString();
        var write = new SqliteConnection(cs);
        write.Open();
        try
        {
            Exec(write, Schema);
            _read = new SqliteConnection(cs);
            _read.Open();
        }
        catch
        {
            write.Dispose();
            throw;
        }
        _writer = Task.Run(() => WriteLoopAsync(write));
    }

    public void Add(HistoryEntry e) => Enqueue(db =>
    {
        using var tx = db.BeginTransaction();
        using (var cmd = db.CreateCommand())
        {
            cmd.CommandText = "INSERT INTO utterances(robot_id, boot, at, src_lang, src_text, tgt_lang, tgt_text, route, audio_ms) " +
                              "VALUES ($r, $b, $at, $sl, $st, $tl, $tt, $route, $ms)";
            cmd.Parameters.AddWithValue("$r", e.RobotId);
            cmd.Parameters.AddWithValue("$b", (object?)e.Boot ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$at", e.At.UtcDateTime.ToString("O", CultureInfo.InvariantCulture));
            cmd.Parameters.AddWithValue("$sl", e.SourceLang);
            cmd.Parameters.AddWithValue("$st", e.SourceText);
            cmd.Parameters.AddWithValue("$tl", e.TargetLang);
            cmd.Parameters.AddWithValue("$tt", e.TranslatedText);
            cmd.Parameters.AddWithValue("$route", e.Route);
            cmd.Parameters.AddWithValue("$ms", e.AudioMs);
            cmd.ExecuteNonQuery();
        }
        if (e.Route is "gemini" or "openrouter" && Languages.IsViEn(e.SourceLang, e.TargetLang)) Learn(db, e);
        tx.Commit();
    });

    static void Learn(SqliteConnection db, HistoryEntry e)
    {
        var (vi, en) = e.SourceLang == "en" ? (e.TranslatedText, e.SourceText) : (e.SourceText, e.TranslatedText);
        string vn = PhraseText.Normalize(vi), enn = PhraseText.Normalize(en);
        if (vn.Length == 0 || enn.Length == 0) return;
        using var update = db.CreateCommand();
        update.CommandText = "UPDATE phrases SET vi = $vi, en = $en, weight = weight + 1 WHERE vi_norm = $vn AND en_norm = $enn";
        update.Parameters.AddWithValue("$vi", vi);
        update.Parameters.AddWithValue("$en", en);
        update.Parameters.AddWithValue("$vn", vn);
        update.Parameters.AddWithValue("$enn", enn);
        if (update.ExecuteNonQuery() > 0) return;
        using var insert = db.CreateCommand();
        insert.CommandText = "INSERT INTO phrases(vi, en, vi_norm, en_norm, source, weight) VALUES ($vi, $en, $vn, $enn, 'gemini', 1)";
        insert.Parameters.AddWithValue("$vi", vi);
        insert.Parameters.AddWithValue("$en", en);
        insert.Parameters.AddWithValue("$vn", vn);
        insert.Parameters.AddWithValue("$enn", enn);
        insert.ExecuteNonQuery();
    }

    const string RowColumns = "id, robot_id, boot, at, src_lang, src_text, tgt_lang, tgt_text, route, audio_ms";

    public IReadOnlyList<HistoryRow> Query(string? robotId, string? text, long? beforeId, int limit)
    {
        var sql = new StringBuilder("SELECT " + RowColumns + " FROM utterances WHERE 1 = 1");
        lock (_readLock)
        {
            using var cmd = _read.CreateCommand();
            if (robotId is { Length: > 0 })
            {
                sql.Append(" AND robot_id = $r");
                cmd.Parameters.AddWithValue("$r", robotId);
            }
            if (text?.Trim() is { Length: > 0 } q)
            {
                sql.Append(@" AND (src_text LIKE $q ESCAPE '\' OR tgt_text LIKE $q ESCAPE '\')");
                cmd.Parameters.AddWithValue("$q", "%" + EscapeLike(q) + "%");
            }
            if (beforeId is { } before)
            {
                sql.Append(" AND id < $b");
                cmd.Parameters.AddWithValue("$b", before);
            }
            sql.Append(" ORDER BY id DESC LIMIT $n");
            cmd.Parameters.AddWithValue("$n", limit);
            cmd.CommandText = sql.ToString();
            using var r = cmd.ExecuteReader();
            var rows = new List<HistoryRow>();
            while (r.Read()) rows.Add(ReadRow(r));
            return rows;
        }
    }

    public HistoryRow? Get(long id)
    {
        lock (_readLock)
        {
            using var cmd = _read.CreateCommand();
            cmd.CommandText = "SELECT " + RowColumns + " FROM utterances WHERE id = $id";
            cmd.Parameters.AddWithValue("$id", id);
            using var r = cmd.ExecuteReader();
            return r.Read() ? ReadRow(r) : null;
        }
    }

    static HistoryRow ReadRow(SqliteDataReader r) => new(r.GetInt64(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2),
        DateTimeOffset.Parse(r.GetString(3), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal),
        r.GetString(4), r.GetString(5), r.GetString(6), r.GetString(7), r.GetString(8), r.GetInt32(9));

    static string EscapeLike(string s) => s.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");

    public short[]? FindTts(string text, string lang, string voice)
    {
        long samples;
        byte[] adpcm;
        lock (_readLock)
        {
            using var cmd = _read.CreateCommand();
            cmd.CommandText = "SELECT samples, adpcm FROM tts_cache WHERE text = $t AND lang = $l AND voice = $v";
            cmd.Parameters.AddWithValue("$t", text);
            cmd.Parameters.AddWithValue("$l", lang);
            cmd.Parameters.AddWithValue("$v", voice);
            using var r = cmd.ExecuteReader();
            if (!r.Read()) return null;
            samples = r.GetInt64(0);
            adpcm = (byte[])r.GetValue(1);
        }
        var pcm = ImaAdpcm.Decode(adpcm);
        if (samples <= 0 || samples > pcm.Length)
        {
            _log.LogWarning("Cache TTS hong cho \"{Text}\" -> xoa", text);
            Enqueue(db =>
            {
                using var del = TtsCommand(db, "DELETE FROM tts_cache WHERE text = $t AND lang = $l AND voice = $v", text, lang, voice);
                del.ExecuteNonQuery();
            });
            return null;
        }
        Enqueue(db =>
        {
            using var hit = TtsCommand(db, "UPDATE tts_cache SET hits = hits + 1 WHERE text = $t AND lang = $l AND voice = $v", text, lang, voice);
            hit.ExecuteNonQuery();
        });
        return pcm.AsSpan(0, (int)samples).ToArray();
    }

    public void PutTts(string text, string lang, string voice, short[] pcm)
    {
        var adpcm = ImaAdpcm.Encode(pcm);
        Enqueue(db =>
        {
            using var cmd = TtsCommand(db,
                "INSERT OR REPLACE INTO tts_cache(text, lang, voice, samples, adpcm, created, hits) VALUES ($t, $l, $v, $n, $a, $c, 0)",
                text, lang, voice);
            cmd.Parameters.AddWithValue("$n", pcm.Length);
            cmd.Parameters.AddWithValue("$a", adpcm);
            cmd.Parameters.AddWithValue("$c", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
            cmd.ExecuteNonQuery();
        });
    }

    static SqliteCommand TtsCommand(SqliteConnection db, string sql, string text, string lang, string voice)
    {
        var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("$t", text);
        cmd.Parameters.AddWithValue("$l", lang);
        cmd.Parameters.AddWithValue("$v", voice);
        return cmd;
    }

    public Task FlushAsync()
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_writes.Writer.TryWrite(_ => done.TrySetResult())) done.TrySetResult();
        return done.Task;
    }

    void Enqueue(Action<SqliteConnection> write)
    {
        if (!_writes.Writer.TryWrite(write)) _log.LogWarning("Lich su da dong, bo qua 1 lan ghi");
    }

    async Task WriteLoopAsync(SqliteConnection db)
    {
        await using (db)
        {
            await foreach (var write in _writes.Reader.ReadAllAsync())
            {
                try { write(db); }
                catch (Exception ex) { _log.LogWarning(ex, "Ghi lich su loi"); }
            }
        }
    }

    static void Exec(SqliteConnection db, string sql)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    public async ValueTask DisposeAsync()
    {
        _writes.Writer.TryComplete();
        await _writer;
        lock (_readLock) _read.Dispose();
    }
}
