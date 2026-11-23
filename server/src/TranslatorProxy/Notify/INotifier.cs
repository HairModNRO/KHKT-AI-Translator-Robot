using TranslatorProxy.Robots;

namespace TranslatorProxy.Notify;

public interface INotifier
{
    Task NotifyUtteranceAsync(string robotId, Utterance utterance);
    Task NotifyOnlineAsync(string robotId, bool online) => Task.CompletedTask;
}

public sealed class NullNotifier : INotifier
{
    public Task NotifyUtteranceAsync(string robotId, Utterance utterance) => Task.CompletedTask;
    public Task NotifyOnlineAsync(string robotId, bool online) => Task.CompletedTask;
}
