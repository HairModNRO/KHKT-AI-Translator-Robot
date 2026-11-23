using TranslatorProxy.Robots;

namespace TranslatorProxy.Notify;

public interface IPushSender
{
    Task SendAsync(string topic, string title, string body, CancellationToken ct);
}

public sealed class PushNotifier(IPushSender sender, TimeSpan offlineDelay, TimeProvider time, ILogger<PushNotifier> log) : INotifier
{
    public const int MaxChars = 200;

    readonly object _gate = new();
    readonly Dictionary<string, (ITimer Timer, long Gen)> _pending = new();
    readonly HashSet<string> _alerted = new();
    long _gen;

    public static string UtteranceTopic(string robotId) => robotId + "-cau";
    public static string StatusTopic(string robotId) => robotId + "-ketnoi";

    public static string Cut(string text)
    {
        text = text.Trim();
        return text.Length <= MaxChars ? text : text[..MaxChars] + "…";
    }

    public Task NotifyUtteranceAsync(string robotId, Utterance utterance)
    {
        if (string.IsNullOrWhiteSpace(utterance.SourceText) || string.IsNullOrWhiteSpace(utterance.TranslatedText))
            return Task.CompletedTask;
        Fire(UtteranceTopic(robotId), Cut(utterance.SourceText), Cut(utterance.TranslatedText));
        return Task.CompletedTask;
    }

    public Task NotifyOnlineAsync(string robotId, bool online)
    {
        bool back = false;
        lock (_gate)
        {
            if (_pending.Remove(robotId, out var p)) p.Timer.Dispose();
            if (online) back = _alerted.Remove(robotId);
            else if (!_alerted.Contains(robotId))
            {
                long gen = ++_gen;
                var timer = time.CreateTimer(_ => OfflineElapsed(robotId, gen), null, offlineDelay, Timeout.InfiniteTimeSpan);
                _pending[robotId] = (timer, gen);
            }
        }
        if (back) Fire(StatusTopic(robotId), "Robot đã kết nối lại", robotId);
        return Task.CompletedTask;
    }

    void OfflineElapsed(string robotId, long gen)
    {
        lock (_gate)
        {
            if (!_pending.TryGetValue(robotId, out var p) || p.Gen != gen) return;
            _pending.Remove(robotId);
            p.Timer.Dispose();
            _alerted.Add(robotId);
        }
        Fire(StatusTopic(robotId), "Robot mất kết nối", robotId);
    }

    void Fire(string topic, string title, string body) => _ = SendSafeAsync(topic, title, body);

    async Task SendSafeAsync(string topic, string title, string body)
    {
        try
        {
            await sender.SendAsync(topic, title, body, CancellationToken.None);
            log.LogInformation("Da gui thong bao {Topic}", topic);
        }
        catch (Exception ex) { log.LogWarning("Gui thong bao {Topic} loi: {Message}", topic, ex.Message); }
    }
}
