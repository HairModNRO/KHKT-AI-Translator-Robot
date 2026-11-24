using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TranslatorProxy.Notify;
using TranslatorProxy.Pipeline;
using TranslatorProxy.Robots;

namespace TranslatorProxy.Tests;

public class RobotSocketTests
{
    static InMemoryRobotStore Store(WebApplicationFactory<Program> f) =>
        (InMemoryRobotStore)f.Services.GetRequiredService<IRobotStore>();

    static async Task<RobotTestClient> ConnectAndHelloAsync(WebApplicationFactory<Program> f)
    {
        var c = await RobotTestClient.ConnectAsync(f);
        await c.SendJsonAsync("""{"type":"hello","fw":"test-1"}""");
        await c.WaitForAsync("config");
        return c;
    }

    [Fact]
    public async Task Hello_ReturnsDefaultConfig_AndMarksOnline()
    {
        await using var f = new WebApplicationFactory<Program>();
        await using var c = await RobotTestClient.ConnectAsync(f);

        await c.SendJsonAsync("""{"type":"hello","fw":"test-1"}""");
        var config = await c.NextJsonAsync();

        Assert.Equal("config", config.GetProperty("type").GetString());
        Assert.Equal(100, config.GetProperty("volume").GetInt32());
        Assert.Equal("auto", config.GetProperty("dir").GetString());
        Assert.False(config.GetProperty("denoise").GetBoolean());
        var robot = Store(f).GetRobot("robot-01")!;
        Assert.True(robot.Online);
        Assert.Equal("test-1", robot.Fw);
    }

    [Fact]
    public async Task WrongKey_IsRejectedWith401()
    {
        await using var f = new WebApplicationFactory<Program>();
        var ex = await Assert.ThrowsAnyAsync<Exception>(() => RobotTestClient.ConnectAsync(f, "sai-khoa"));
        Assert.Contains("401", ex.Message);
    }

    [Fact]
    public async Task FullUtterance_StatesTtsAndHistory()
    {
        await using var f = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseSetting("Audio:TtsSpeed", "1"));
        await using var c = await ConnectAndHelloAsync(f);

        await c.SendJsonAsync("""{"type":"start"}""");
        Assert.Equal("state:listening", RobotTestClient.Label(await c.NextJsonAsync()));
        await c.SendToneAsync(1000);
        await c.SendJsonAsync("""{"type":"end"}""");

        var labels = new List<string>();
        while (labels.LastOrDefault() != "state:idle")
            labels.Add(RobotTestClient.Label(await c.NextJsonAsync()));

        Assert.Equal(new[] { "state:translating", "state:speaking", "tts_start", "tts_end", "state:idle" }, labels);
        Assert.Equal(9 * 4000 * 2, c.BinaryBytes);
        var u = Assert.Single(Store(f).GetUtterances("robot-01"));
        Assert.Equal(("vi", "en", "ok", 1000), (u.SourceLang, u.TargetLang, u.Status, u.AudioMs));
        Assert.Equal("Xin chào, đây là câu thử (1000 ms)", u.SourceText);
        Assert.Equal("[EN] Xin chào, đây là câu thử (1000 ms)", u.TranslatedText);
        Assert.Equal(RobotStates.Idle, Store(f).GetRobot("robot-01")!.State);
    }

    [Fact]
    public async Task SettingsChange_PushesClampedConfig()
    {
        await using var f = new WebApplicationFactory<Program>();
        await using var c = await ConnectAndHelloAsync(f);

        await Store(f).UpdateSettingsAsync("robot-01", new RobotSettings("en-vi", true, 120));
        var config = await c.WaitForAsync("config");

        Assert.Equal(100, config.GetProperty("volume").GetInt32());
        Assert.Equal("auto", config.GetProperty("dir").GetString());
        Assert.True(config.GetProperty("denoise").GetBoolean());
    }

    [Fact]
    public async Task StartWhileProcessing_ReturnsBusy()
    {
        await using var f = new WebApplicationFactory<Program>();
        await using var c = await ConnectAndHelloAsync(f);

        await c.SendJsonAsync("""{"type":"start"}""");
        await c.SendToneAsync(300);
        await c.SendJsonAsync("""{"type":"end"}""");
        await c.SendJsonAsync("""{"type":"start"}""");

        var error = await c.WaitForAsync("error");
        Assert.Equal("busy", error.GetProperty("msg").GetString());
    }

    [Fact]
    public async Task LongUtterance_EndsAutomatically()
    {
        await using var f = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
            b.ConfigureAppConfiguration((_, cfg) =>
                cfg.AddInMemoryCollection(new Dictionary<string, string?> { ["Robot:MaxUtteranceSeconds"] = "1" })));
        await using var c = await ConnectAndHelloAsync(f);

        await c.SendJsonAsync("""{"type":"start"}""");
        await c.SendToneAsync(1500);

        await c.WaitForAsync("state", RobotStates.Translating);
    }

    [Fact]
    public async Task PairEnVi_FullUtterance()
    {
        await using var f = new WebApplicationFactory<Program>();
        await using var c = await ConnectAndHelloAsync(f);
        await Store(f).UpdateSettingsAsync("robot-01", new RobotSettings("pair", false, 30, "en", "en", "vi"));
        await c.WaitForAsync("config");

        await c.SendJsonAsync("""{"type":"start"}""");
        await c.SendToneAsync(1000);
        await c.SendJsonAsync("""{"type":"end"}""");
        await c.WaitForAsync("state", RobotStates.Idle);

        var u = Assert.Single(Store(f).GetUtterances("robot-01"));
        Assert.Equal(("en", "vi"), (u.SourceLang, u.TargetLang));
        Assert.Equal("Hello, this is a test sentence (1000 ms)", u.SourceText);
        Assert.StartsWith("[VI] ", u.TranslatedText);
    }

    [Fact]
    public async Task ForeignTarget_OnMockProviders_SendsUnsupportedError()
    {
        await using var f = new WebApplicationFactory<Program>();
        await using var c = await ConnectAndHelloAsync(f);
        await Store(f).UpdateSettingsAsync("robot-01", new RobotSettings("from-vi", false, 30, "ko"));
        await c.WaitForAsync("config");

        await c.SendJsonAsync("""{"type":"start"}""");
        await c.SendToneAsync(1000);
        await c.SendJsonAsync("""{"type":"end"}""");

        var error = await c.WaitForAsync("error");
        Assert.Equal("ngôn ngữ ko chưa hỗ trợ ở chế độ này", error.GetProperty("msg").GetString());
        await c.WaitForAsync("state", RobotStates.Idle);
        var u = Assert.Single(Store(f).GetUtterances("robot-01"));
        Assert.Equal(("error", "auto", "auto"), (u.Status, u.SourceLang, u.TargetLang));
    }

    [Fact]
    public async Task SettingsChangeMidUtterance_AppliesToNextUtterance()
    {
        await using var f = new WebApplicationFactory<Program>();
        await using var c = await ConnectAndHelloAsync(f);

        await c.SendJsonAsync("""{"type":"start"}""");
        await c.WaitForAsync("state", RobotStates.Listening);
        await c.SendToneAsync(200);
        await Store(f).UpdateSettingsAsync("robot-01", new RobotSettings("pair", false, 30, "en", "en", "vi"));
        await c.WaitForAsync("config");
        await c.SendJsonAsync("""{"type":"end"}""");
        await c.WaitForAsync("state", RobotStates.Idle);

        var u = Assert.Single(Store(f).GetUtterances("robot-01"));
        Assert.Equal("vi", u.SourceLang);
    }

    [Fact]
    public async Task Reconnect_KeepsRobotOnline()
    {
        await using var f = new WebApplicationFactory<Program>();
        var c1 = await ConnectAndHelloAsync(f);
        await using var c2 = await ConnectAndHelloAsync(f);
        try { await c1.CloseAsync(); } catch { }
        await c1.DisposeAsync();

        await Task.Delay(500);
        Assert.True(Store(f).GetRobot("robot-01")!.Online);

        await c2.SendJsonAsync("""{"type":"start"}""");
        await c2.SendToneAsync(200);
        await c2.SendJsonAsync("""{"type":"end"}""");
        await c2.WaitForAsync("state", RobotStates.Idle);
    }

    [Fact]
    public async Task ConcurrentReconnects_LeaveOneLiveSession()
    {
        await using var f = new WebApplicationFactory<Program>();
        await using var c1 = await ConnectAndHelloAsync(f);
        var conns = await Task.WhenAll(RobotTestClient.ConnectAsync(f), RobotTestClient.ConnectAsync(f));
        await using var c2 = conns[0];
        await using var c3 = conns[1];
        await Task.Delay(500);

        async Task<bool> AnswersAsync(RobotTestClient c)
        {
            try
            {
                await c.SendJsonAsync("""{"type":"hello","fw":"x"}""");
                await c.WaitForAsync("config").WaitAsync(TimeSpan.FromSeconds(2));
                return true;
            }
            catch { return false; }
        }

        var live = (await Task.WhenAll(AnswersAsync(c1), AnswersAsync(c2), AnswersAsync(c3))).Count(x => x);
        Assert.Equal(1, live);
        Assert.True(Store(f).GetRobot("robot-01")!.Online);
    }

    [Fact]
    public async Task Tts_IsPaced_NotDumped()
    {
        await using var f = new WebApplicationFactory<Program>();
        await using var c = await ConnectAndHelloAsync(f);

        await c.SendJsonAsync("""{"type":"start"}""");
        await c.SendToneAsync(1000);
        await c.SendJsonAsync("""{"type":"end"}""");
        await c.WaitForAsync("tts_start");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await c.WaitForAsync("tts_end");

        Assert.True(clock.ElapsedMilliseconds >= 1200, $"tts qua nhanh: {clock.ElapsedMilliseconds} ms");
    }

    [Fact]
    public async Task AdpcmRobot_GetsCompressedTts_SentAhead()
    {
        await using var f = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseSetting("Audio:TtsSpeed", "1"));
        await using var c = await RobotTestClient.ConnectAsync(f);
        await c.SendJsonAsync("""{"type":"hello","fw":"t5","codec":"ima-adpcm","buf":98304}""");
        await c.WaitForAsync("config");

        await c.SendJsonAsync("""{"type":"start"}""");
        await c.SendAdpcmToneAsync(1000);
        await c.SendJsonAsync("""{"type":"end"}""");
        var start = await c.WaitForAsync("tts_start");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await c.WaitForAsync("tts_end");

        Assert.Equal("ima-adpcm", start.GetProperty("codec").GetString());
        Assert.Equal(9 * 4000 / 2, c.BinaryBytes);
        Assert.True(clock.ElapsedMilliseconds < 1000, $"tts gui cham: {clock.ElapsedMilliseconds} ms");
        await c.WaitForAsync("state", "idle");
        var u = Assert.Single(Store(f).GetUtterances("robot-01"));
        Assert.Equal(1000, u.AudioMs);
    }

    sealed class LongTts : ITextToSpeech
    {
        public Task<TtsAudio> SynthesizeAsync(string text, string lang, CancellationToken ct) =>
            Task.FromResult(new TtsAudio(new short[16000 * 7], 16000));
    }

    [Fact]
    public async Task AdpcmRobot_LongTts_SendsAtMostMaxLeadAhead()
    {
        await using var f = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseSetting("Audio:TtsSpeed", "1");
            b.ConfigureTestServices(s => s.AddSingleton<ITextToSpeech, LongTts>());
        });
        await using var c = await RobotTestClient.ConnectAsync(f);
        await c.SendJsonAsync("""{"type":"hello","fw":"t5","codec":"ima-adpcm","buf":98304}""");
        await c.WaitForAsync("config");

        await c.SendJsonAsync("""{"type":"start"}""");
        await c.SendAdpcmToneAsync(1000);
        await c.SendJsonAsync("""{"type":"end"}""");
        await c.WaitForAsync("tts_start");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await c.WaitForAsync("tts_end");

        double expected = 7 - RobotSession.MaxLead.TotalSeconds;
        Assert.InRange(clock.Elapsed.TotalSeconds, expected - 0.5, expected + 1.5);
    }

    sealed class BrokenStt : ISpeechToText
    {
        public Task<SttResult> TranscribeAsync(short[] pcm, RobotSettings settings, IReadOnlyList<TranslatorProxy.History.ContextTurn> history, CancellationToken ct) =>
            throw new InvalidOperationException("stt hong");
    }

    [Fact]
    public async Task PipelineError_SendsError_StoresErrorUtterance()
    {
        await using var f = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
            b.ConfigureTestServices(s => s.AddSingleton<ISpeechToText, BrokenStt>()));
        await using var c = await ConnectAndHelloAsync(f);

        await c.SendJsonAsync("""{"type":"start"}""");
        await c.SendToneAsync(200);
        await c.SendJsonAsync("""{"type":"end"}""");

        var error = await c.WaitForAsync("error");
        Assert.Equal("stt hong", error.GetProperty("msg").GetString());
        await c.WaitForAsync("state", RobotStates.Idle);
        var u = Assert.Single(Store(f).GetUtterances("robot-01"));
        Assert.Equal(("error", "stt hong"), (u.Status, u.Error));
    }

    [Fact]
    public async Task Disconnect_MarksOffline()
    {
        await using var f = new WebApplicationFactory<Program>();
        var c = await ConnectAndHelloAsync(f);
        await c.CloseAsync();
        await c.DisposeAsync();

        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (Store(f).GetRobot("robot-01")!.Online && DateTime.UtcNow < deadline)
            await Task.Delay(50);
        Assert.False(Store(f).GetRobot("robot-01")!.Online);
    }

    sealed class HangingAddStore(IRobotStore inner) : IRobotStore
    {
        public Task SetOnlineAsync(string robotId, bool online, string? fw) => inner.SetOnlineAsync(robotId, online, fw);
        public Task TouchAsync(string robotId) => inner.TouchAsync(robotId);
        public Task SetStateAsync(string robotId, string state) => inner.SetStateAsync(robotId, state);
        public Task AddUtteranceAsync(string robotId, Utterance utterance) => new TaskCompletionSource().Task;
        public Task<RobotSettings> GetSettingsAsync(string robotId) => inner.GetSettingsAsync(robotId);
        public Task UpdateSettingsAsync(string robotId, RobotSettings settings) => inner.UpdateSettingsAsync(robotId, settings);
        public IAsyncDisposable WatchSettings(string robotId, Func<RobotSettings, Task> onChange) =>
            inner.WatchSettings(robotId, onChange);
    }

    sealed class RecordingNotifier : INotifier
    {
        public readonly List<bool> Online = new();
        public Task NotifyUtteranceAsync(string robotId, Utterance utterance) => Task.CompletedTask;
        public Task NotifyOnlineAsync(string robotId, bool online)
        {
            lock (Online) Online.Add(online);
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task Session_ReportsOnlineThenOffline_ToNotifier()
    {
        var notifier = new RecordingNotifier();
        await using var f = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
            b.ConfigureTestServices(s => s.AddSingleton<INotifier>(notifier)));
        var c = await ConnectAndHelloAsync(f);
        await c.CloseAsync();
        await c.DisposeAsync();
        for (int i = 0; i < 50 && !notifier.Online.Contains(false); i++) await Task.Delay(100);
        Assert.Equal([true, false], notifier.Online);
    }

    sealed class HangingNotifier : INotifier
    {
        public Task NotifyUtteranceAsync(string robotId, Utterance utterance) => new TaskCompletionSource().Task;
    }

    [Fact]
    public async Task HangingStoreAndNotifier_DoNotBlockAudio()
    {
        await using var f = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
            b.UseSetting("Audio:TtsSpeed", "1").ConfigureTestServices(s =>
            {
                s.AddSingleton<IRobotStore>(new HangingAddStore(new InMemoryRobotStore()));
                s.AddSingleton<INotifier, HangingNotifier>();
            }));
        await using var c = await ConnectAndHelloAsync(f);

        await c.SendJsonAsync("""{"type":"start"}""");
        await c.SendToneAsync(1000);
        await c.SendJsonAsync("""{"type":"end"}""");

        await c.WaitForAsync("tts_start");
        await c.WaitForAsync("tts_end");
        await c.WaitForAsync("state", RobotStates.Idle);
        Assert.Equal(9 * 4000 * 2, c.BinaryBytes);
    }

    sealed class TimeoutStt : ISpeechToText
    {
        public Task<SttResult> TranscribeAsync(short[] pcm, RobotSettings settings, IReadOnlyList<TranslatorProxy.History.ContextTurn> history, CancellationToken ct) =>
            throw new TaskCanceledException("timeout");
    }

    [Fact]
    public async Task ProviderTimeout_SendsErrorAndStoresErrorUtterance()
    {
        await using var f = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
            b.ConfigureTestServices(s => s.AddSingleton<ISpeechToText, TimeoutStt>()));
        await using var c = await ConnectAndHelloAsync(f);

        await c.SendJsonAsync("""{"type":"start"}""");
        await c.SendToneAsync(200);
        await c.SendJsonAsync("""{"type":"end"}""");

        var error = await c.WaitForAsync("error");
        Assert.Equal("timeout", error.GetProperty("msg").GetString());
        await c.WaitForAsync("state", RobotStates.Idle);
        var u = Assert.Single(Store(f).GetUtterances("robot-01"));
        Assert.Equal("error", u.Status);
    }

    sealed class HangingStt : ISpeechToText
    {
        public async Task<SttResult> TranscribeAsync(short[] pcm, RobotSettings settings, IReadOnlyList<TranslatorProxy.History.ContextTurn> history, CancellationToken ct)
        {
            await Task.Delay(Timeout.Infinite, ct);
            return new SttResult("", "vi");
        }
    }

    [Fact]
    public async Task Disconnect_CancelsInFlightUtterance()
    {
        await using var f = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
            b.ConfigureTestServices(s => s.AddSingleton<ISpeechToText, HangingStt>()));
        var c = await ConnectAndHelloAsync(f);

        await c.SendJsonAsync("""{"type":"start"}""");
        await c.SendToneAsync(200);
        await c.SendJsonAsync("""{"type":"end"}""");
        await c.WaitForAsync("state", RobotStates.Translating);
        await c.CloseAsync();
        await c.DisposeAsync();

        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (Store(f).GetRobot("robot-01")!.Online && DateTime.UtcNow < deadline)
            await Task.Delay(50);
        Assert.False(Store(f).GetRobot("robot-01")!.Online);
    }

    [Fact]
    public async Task SilentUtterance_ReturnsNoSpeech_NoHistory()
    {
        await using var f = new WebApplicationFactory<Program>();
        await using var c = await ConnectAndHelloAsync(f);

        await c.SendJsonAsync("""{"type":"start"}""");
        await c.SendSilenceAsync(1000);
        await c.SendJsonAsync("""{"type":"end"}""");

        var error = await c.WaitForAsync("error");
        Assert.Equal("no_speech", error.GetProperty("msg").GetString());
        await c.WaitForAsync("state", RobotStates.Idle);
        Assert.Equal(0, c.BinaryBytes);
        Assert.Empty(Store(f).GetUtterances("robot-01"));
    }
}
