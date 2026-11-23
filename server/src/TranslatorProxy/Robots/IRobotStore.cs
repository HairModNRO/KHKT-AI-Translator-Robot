namespace TranslatorProxy.Robots;

public interface IRobotStore
{
    Task SetOnlineAsync(string robotId, bool online, string? fw);
    Task TouchAsync(string robotId);
    Task SetStateAsync(string robotId, string state);
    Task AddUtteranceAsync(string robotId, Utterance utterance);
    Task<RobotSettings> GetSettingsAsync(string robotId);
    Task UpdateSettingsAsync(string robotId, RobotSettings settings);
    IAsyncDisposable WatchSettings(string robotId, Func<RobotSettings, Task> onChange);
}
