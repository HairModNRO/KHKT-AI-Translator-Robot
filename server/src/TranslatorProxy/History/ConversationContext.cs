using System.Collections.Concurrent;
using Microsoft.Extensions.Options;

namespace TranslatorProxy.History;

public sealed record ContextTurn(string SourceLang, string SourceText, string TargetLang, string TranslatedText);

public sealed class ConversationContext(IOptions<HistoryOptions> options)
{
    readonly int _max = Math.Max(0, options.Value.ContextTurns);
    readonly ConcurrentDictionary<string, Entry> _robots = new();

    sealed class Entry
    {
        public readonly Lock Lock = new();
        public readonly List<ContextTurn> Turns = [];
        public string? Boot;
    }

    Entry Get(string robotId) => _robots.GetOrAdd(robotId, _ => new Entry());

    public void OnHello(string robotId, string? boot)
    {
        var e = Get(robotId);
        lock (e.Lock)
        {
            if (boot is null || boot != e.Boot) e.Turns.Clear();
            e.Boot = boot;
        }
    }

    public static bool IsTrusted(string route) => route != "offline-mt" && !route.EndsWith("-fuzzy", StringComparison.Ordinal);

    public IReadOnlyList<ContextTurn> Recent(string robotId)
    {
        if (!_robots.TryGetValue(robotId, out var e)) return [];
        lock (e.Lock) return e.Turns.ToArray();
    }

    public void Append(string robotId, ContextTurn turn)
    {
        if (_max == 0) return;
        var e = Get(robotId);
        lock (e.Lock)
        {
            e.Turns.Add(turn);
            if (e.Turns.Count > _max) e.Turns.RemoveRange(0, e.Turns.Count - _max);
        }
    }
}
