using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using TranslatorProxy.Notify;
using TranslatorProxy.Robots;

namespace TranslatorProxy.Tests;

public class PushNotifierTests
{
    sealed class FakeSender : IPushSender
    {
        public readonly List<(string Topic, string Title, string Body)> Sent = new();
        public Exception? Fail;

        public Task SendAsync(string topic, string title, string body, CancellationToken ct)
        {
            lock (Sent) Sent.Add((topic, title, body));
            return Fail is null ? Task.CompletedTask : Task.FromException(Fail);
        }
    }

    static Utterance Utt(string src, string tgt) => new("vi", "en", src, tgt, DateTimeOffset.UtcNow, 1000, "ok", null);

    static (PushNotifier Notifier, FakeSender Sender, FakeTimeProvider Time) Make()
    {
        var sender = new FakeSender();
        var time = new FakeTimeProvider();
        return (new PushNotifier(sender, TimeSpan.FromSeconds(20), time, NullLogger<PushNotifier>.Instance), sender, time);
    }

    [Fact]
    public async Task Utterance_SendsSourceAsTitle_TranslationAsBody()
    {
        var (n, s, _) = Make();
        await n.NotifyUtteranceAsync("robot-01", Utt("Xin chào", "Hello"));
        Assert.Equal([("robot-01-cau", "Xin chào", "Hello")], s.Sent);
    }

    [Fact]
    public async Task LongText_IsCutTo200_WithEllipsis()
    {
        var (n, s, _) = Make();
        await n.NotifyUtteranceAsync("robot-01", Utt(new string('a', 250), "ok"));
        var title = Assert.Single(s.Sent).Title;
        Assert.Equal(new string('a', 200) + "…", title);
    }

    [Fact]
    public async Task EmptyText_SendsNothing()
    {
        var (n, s, _) = Make();
        await n.NotifyUtteranceAsync("robot-01", Utt("  ", "Hello"));
        await n.NotifyUtteranceAsync("robot-01", Utt("Xin chào", ""));
        Assert.Empty(s.Sent);
    }

    [Fact]
    public async Task ShortOutage_SendsNothing()
    {
        var (n, s, t) = Make();
        await n.NotifyOnlineAsync("robot-01", false);
        t.Advance(TimeSpan.FromSeconds(19));
        await n.NotifyOnlineAsync("robot-01", true);
        t.Advance(TimeSpan.FromSeconds(30));
        Assert.Empty(s.Sent);
    }

    [Fact]
    public async Task LongOutage_SendsLost_ThenBack()
    {
        var (n, s, t) = Make();
        await n.NotifyOnlineAsync("robot-01", true);
        await n.NotifyOnlineAsync("robot-01", false);
        t.Advance(TimeSpan.FromSeconds(20));
        Assert.Equal([("robot-01-ketnoi", "Robot mất kết nối", "robot-01")], s.Sent);
        await n.NotifyOnlineAsync("robot-01", true);
        Assert.Equal(("robot-01-ketnoi", "Robot đã kết nối lại", "robot-01"), s.Sent[1]);
        Assert.Equal(2, s.Sent.Count);
    }

    [Fact]
    public async Task OfflineAgain_AfterAlert_DoesNotRealert()
    {
        var (n, s, t) = Make();
        await n.NotifyOnlineAsync("robot-01", false);
        t.Advance(TimeSpan.FromSeconds(20));
        await n.NotifyOnlineAsync("robot-01", false);
        t.Advance(TimeSpan.FromSeconds(20));
        Assert.Single(s.Sent);
    }

    [Fact]
    public async Task SenderFailure_DoesNotThrow()
    {
        var (n, s, _) = Make();
        s.Fail = new InvalidOperationException("fcm down");
        await n.NotifyUtteranceAsync("robot-01", Utt("Xin chào", "Hello"));
        Assert.Single(s.Sent);
    }
}
