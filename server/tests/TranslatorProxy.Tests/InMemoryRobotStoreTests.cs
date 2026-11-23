using TranslatorProxy.Robots;

namespace TranslatorProxy.Tests;

public class InMemoryRobotStoreTests
{
    [Fact]
    public async Task GetSettings_CreatesDefault()
    {
        var store = new InMemoryRobotStore();
        Assert.Equal(RobotSettings.Default, await store.GetSettingsAsync("r1"));
    }

    [Fact]
    public async Task UpdateSettings_NotifiesWatcher_UntilDisposed()
    {
        var store = new InMemoryRobotStore();
        var seen = new List<RobotSettings>();
        var watch = store.WatchSettings("r1", s => { seen.Add(s); return Task.CompletedTask; });

        await store.UpdateSettingsAsync("r1", new RobotSettings("en-vi", true, 10));
        await store.UpdateSettingsAsync("r2", new RobotSettings("en-vi", true, 20));
        await watch.DisposeAsync();
        await store.UpdateSettingsAsync("r1", new RobotSettings("vi-en", false, 5));

        Assert.Equal(new[] { new RobotSettings("en-vi", true, 10) }, seen);
        Assert.Equal(new RobotSettings("vi-en", false, 5), await store.GetSettingsAsync("r1"));
    }

    [Fact]
    public async Task Online_State_Offline_ResetsToIdle()
    {
        var store = new InMemoryRobotStore();
        await store.SetOnlineAsync("r1", true, "1.0");
        await store.SetStateAsync("r1", RobotStates.Speaking);
        var before = store.GetRobot("r1")!;
        Assert.True(before.Online);
        Assert.Equal(RobotStates.Speaking, before.State);

        await store.SetOnlineAsync("r1", false, null);
        var r = store.GetRobot("r1")!;
        Assert.False(r.Online);
        Assert.Equal(RobotStates.Idle, r.State);
        Assert.Equal("1.0", r.Fw);
    }

    [Fact]
    public async Task AddUtterance_IsListed()
    {
        var store = new InMemoryRobotStore();
        var u = new Utterance("vi", "en", "a", "[EN] a", DateTimeOffset.UtcNow, 1000, "ok", null);
        await store.AddUtteranceAsync("r1", u);
        Assert.Equal(new[] { u }, store.GetUtterances("r1"));
        Assert.Empty(store.GetUtterances("r2"));
    }
}
