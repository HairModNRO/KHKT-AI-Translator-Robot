using TranslatorProxy.Robots;

namespace TranslatorProxy.Notify;

public interface INotifier
{
    Task NotifyUtteranceAsync(string robotId, Utterance utterance);
}

public sealed class NullNotifier : INotifier
{
    public Task NotifyUtteranceAsync(string robotId, Utterance utterance) => Task.CompletedTask;
}
