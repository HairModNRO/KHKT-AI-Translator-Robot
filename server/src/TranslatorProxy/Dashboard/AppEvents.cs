using System.Text.Json;
using System.Threading.Channels;
using TranslatorProxy.Pipeline;
using TranslatorProxy.Robots;

namespace TranslatorProxy.Dashboard;

public sealed record RobotStatus(string Robot, bool Online, string State, string? Fw, string? Boot);

public sealed class AppSubscription(ChannelReader<string> reader, Action unsubscribe) : IDisposable
{
    public ChannelReader<string> Reader => reader;

    public void Dispose() => unsubscribe();
}

public sealed class AppEvents
{
    public const int SubscriberCapacity = 64;

    readonly Lock _gate = new();
    readonly Dictionary<string, RobotStatus> _status = new();
    readonly List<Channel<string>> _subscribers = [];

    public RobotStatus Status(string robotId)
    {
        lock (_gate) return Current(robotId);
    }

    public IReadOnlyList<RobotStatus> Statuses()
    {
        lock (_gate) return _status.Values.ToList();
    }

    public void Online(string robotId, bool online, string? fw = null, string? boot = null) =>
        Update(robotId, s => s with
        {
            Online = online,
            State = online ? s.State : RobotStates.Idle,
            Fw = fw ?? s.Fw,
            Boot = boot ?? s.Boot,
        });

    public void State(string robotId, string state) => Update(robotId, s => s with { State = state });

    public void Utterance(string robotId, PipelineResult r, int audioMs, DateTimeOffset at)
    {
        string json = JsonSerializer.Serialize(new
        {
            type = "utterance",
            robot = robotId,
            at,
            srcLang = r.SourceLang,
            srcText = r.SourceText,
            tgtLang = r.TargetLang,
            tgtText = r.TranslatedText,
            route = r.Route,
            audioMs,
            times = new { pre = r.Times.PreMs, stt = r.Times.SttMs, mt = r.Times.MtMs, tts = r.Times.TtsMs },
            cost = r.Cost,
        });
        lock (_gate) Publish(json);
    }

    public static string StateJson(RobotStatus s) =>
        JsonSerializer.Serialize(new { type = "state", robot = s.Robot, online = s.Online, state = s.State, fw = s.Fw, boot = s.Boot });

    public AppSubscription Subscribe()
    {
        var channel = Channel.CreateBounded<string>(new BoundedChannelOptions(SubscriberCapacity)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
        });
        lock (_gate) _subscribers.Add(channel);
        return new AppSubscription(channel.Reader, () =>
        {
            lock (_gate) _subscribers.Remove(channel);
            channel.Writer.TryComplete();
        });
    }

    void Update(string robotId, Func<RobotStatus, RobotStatus> change)
    {
        lock (_gate)
        {
            var next = change(Current(robotId));
            _status[robotId] = next;
            Publish(StateJson(next));
        }
    }

    void Publish(string json)
    {
        foreach (var channel in _subscribers) channel.Writer.TryWrite(json);
    }

    RobotStatus Current(string robotId) =>
        _status.GetValueOrDefault(robotId) ?? new RobotStatus(robotId, false, RobotStates.Idle, null, null);
}
