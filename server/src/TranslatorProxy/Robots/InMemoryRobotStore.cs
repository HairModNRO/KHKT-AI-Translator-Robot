namespace TranslatorProxy.Robots;

public sealed class InMemoryRobotStore : IRobotStore
{
    public sealed record RobotRecord(bool Online, string State, string? Fw, DateTimeOffset LastSeen);

    readonly object _gate = new();
    readonly Dictionary<string, RobotRecord> _robots = new();
    readonly Dictionary<string, RobotSettings> _settings = new();
    readonly Dictionary<string, List<Utterance>> _utterances = new();
    readonly List<(string RobotId, Func<RobotSettings, Task> OnChange)> _watchers = new();

    public RobotRecord? GetRobot(string robotId)
    {
        lock (_gate) return _robots.GetValueOrDefault(robotId);
    }

    public IReadOnlyList<Utterance> GetUtterances(string robotId)
    {
        lock (_gate) return _utterances.TryGetValue(robotId, out var list) ? list.ToList() : [];
    }

    public Task SetOnlineAsync(string robotId, bool online, string? fw)
    {
        lock (_gate)
        {
            var r = Current(robotId);
            _robots[robotId] = r with
            {
                Online = online,
                Fw = fw ?? r.Fw,
                State = online ? r.State : RobotStates.Idle,
                LastSeen = DateTimeOffset.UtcNow,
            };
        }
        return Task.CompletedTask;
    }

    public Task TouchAsync(string robotId)
    {
        lock (_gate) _robots[robotId] = Current(robotId) with { LastSeen = DateTimeOffset.UtcNow };
        return Task.CompletedTask;
    }

    public Task SetStateAsync(string robotId, string state)
    {
        lock (_gate) _robots[robotId] = Current(robotId) with { State = state };
        return Task.CompletedTask;
    }

    public Task AddUtteranceAsync(string robotId, Utterance utterance)
    {
        lock (_gate)
        {
            if (!_utterances.TryGetValue(robotId, out var list)) _utterances[robotId] = list = [];
            list.Add(utterance);
        }
        return Task.CompletedTask;
    }

    public Task<RobotSettings> GetSettingsAsync(string robotId)
    {
        lock (_gate)
        {
            if (!_settings.TryGetValue(robotId, out var s)) _settings[robotId] = s = RobotSettings.Default;
            return Task.FromResult(s);
        }
    }

    public IAsyncDisposable WatchSettings(string robotId, Func<RobotSettings, Task> onChange)
    {
        var entry = (robotId, onChange);
        lock (_gate) _watchers.Add(entry);
        return new Unsubscribe(() => { lock (_gate) _watchers.Remove(entry); });
    }

    public async Task UpdateSettingsAsync(string robotId, RobotSettings settings)
    {
        List<Func<RobotSettings, Task>> targets;
        lock (_gate)
        {
            _settings[robotId] = settings;
            targets = _watchers.Where(w => w.RobotId == robotId).Select(w => w.OnChange).ToList();
        }
        foreach (var onChange in targets) await onChange(settings);
    }

    RobotRecord Current(string robotId) =>
        _robots.GetValueOrDefault(robotId) ?? new RobotRecord(false, RobotStates.Idle, null, DateTimeOffset.MinValue);

    sealed class Unsubscribe(Action action) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            action();
            return ValueTask.CompletedTask;
        }
    }
}
