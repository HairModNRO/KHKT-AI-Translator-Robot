using Microsoft.Extensions.Options;

namespace TranslatorProxy.Pipeline.Offline;

public sealed class OnlineGate(TimeProvider clock, IOptions<OfflineOptions> options)
{
    readonly TimeSpan _retry = TimeSpan.FromSeconds(options.Value.RetryOnlineSeconds);
    long _downUntilTicks;

    public bool IsDown => clock.GetUtcNow().UtcTicks < Interlocked.Read(ref _downUntilTicks);

    public void Failed() => Interlocked.Exchange(ref _downUntilTicks, (clock.GetUtcNow() + _retry).UtcTicks);

    public void Succeeded() => Interlocked.Exchange(ref _downUntilTicks, 0);
}
