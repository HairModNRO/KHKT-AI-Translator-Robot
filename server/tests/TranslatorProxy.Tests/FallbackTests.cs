using Microsoft.Extensions.Logging.Abstractions;
using TranslatorProxy.History;
using TranslatorProxy.Pipeline;
using TranslatorProxy.Robots;

namespace TranslatorProxy.Tests;

public class FallbackTests
{
    sealed class Provider(string name) : ISpeechToText, ITranslator, ITextToSpeech
    {
        public Exception? Fail;
        public bool Hang;
        public int SttCalls, MtCalls, TtsCalls;

        public async Task<SttResult> TranscribeAsync(short[] pcm, RobotSettings settings, IReadOnlyList<ContextTurn> history, CancellationToken ct)
        {
            SttCalls++;
            if (Hang) await Task.Delay(Timeout.Infinite, ct);
            if (Fail is not null) throw Fail;
            return new SttResult($" {name} text ", "vi");
        }

        public Task<Translation> TranslateAsync(string text, string from, string to, CancellationToken ct)
        {
            MtCalls++;
            return Task.FromResult(new Translation($"{name}: {text}", name));
        }

        public async Task<TtsAudio> SynthesizeAsync(string text, string lang, CancellationToken ct)
        {
            TtsCalls++;
            if (Hang) await Task.Delay(Timeout.Infinite, ct);
            if (Fail is not null) throw Fail;
            return new TtsAudio([1], 16000, name);
        }
    }

    sealed class ManualClock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 11, 23, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    static FallbackSpeechTranslator Stt(Provider a, Provider b, TimeProvider? clock = null) =>
        new(a, a, b, b, NullLogger<FallbackSpeechTranslator>.Instance, clock);

    [Fact]
    public async Task PrimaryOk_SecondaryUnused_TranslationFromPrimary()
    {
        var a = new Provider("openrouter");
        var b = new Provider("gemini");
        var f = Stt(a, b);
        var s = await f.TranscribeAsync([], RobotSettings.Default, [], default);
        Assert.Equal(new Translation("openrouter: openrouter text", "openrouter"), await f.TranslateAsync(s.Text.Trim(), "vi", "en", default));
        Assert.Equal((1, 0, 0), (a.SttCalls, b.SttCalls, b.MtCalls));
    }

    [Fact]
    public async Task PrimaryThrows_UsesSecondary_TranslationFromSecondary()
    {
        var a = new Provider("openrouter") { Fail = new HttpRequestException("402") };
        var b = new Provider("gemini");
        var f = Stt(a, b);
        var s = await f.TranscribeAsync([], RobotSettings.Default, [], default);
        Assert.Equal("gemini text", s.Text.Trim());
        Assert.Equal(new Translation("gemini: gemini text", "gemini"), await f.TranslateAsync("gemini text", "vi", "en", default));
        Assert.Equal(0, a.MtCalls);
    }

    [Fact]
    public async Task PrimaryOwnTimeout_UsesSecondary()
    {
        var a = new Provider("openrouter") { Fail = new TaskCanceledException("timeout") };
        var b = new Provider("gemini");
        var f = Stt(a, b);
        var s = await f.TranscribeAsync([], RobotSettings.Default, [], default);
        Assert.Equal("gemini text", s.Text.Trim());
        a.Fail = null;
        var again = await f.TranscribeAsync([], RobotSettings.Default, [], default);
        Assert.Equal("openrouter text", again.Text.Trim());
        Assert.Equal(2, a.SttCalls);
    }

    [Fact]
    public async Task CallerCancellation_IsNotSwallowed()
    {
        var a = new Provider("openrouter") { Hang = true };
        var b = new Provider("gemini");
        using var cts = new CancellationTokenSource(100);
        var f = Stt(a, b);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => f.TranscribeAsync([], RobotSettings.Default, [], cts.Token));
        Assert.Equal(0, b.SttCalls);
        a.Hang = false;
        await f.TranscribeAsync([], RobotSettings.Default, [], default);
        Assert.Equal((2, 0), (a.SttCalls, b.SttCalls));
    }

    [Fact]
    public async Task PrimaryFails_SkippedFor60s_ThenRetried()
    {
        var clock = new ManualClock();
        var a = new Provider("openrouter") { Fail = new HttpRequestException("402") };
        var b = new Provider("gemini");
        var f = Stt(a, b, clock);
        await f.TranscribeAsync([], RobotSettings.Default, [], default);
        Assert.Equal((1, 1), (a.SttCalls, b.SttCalls));
        a.Fail = null;
        clock.Now += TimeSpan.FromSeconds(59);
        var s = await f.TranscribeAsync([], RobotSettings.Default, [], default);
        Assert.Equal((1, 2), (a.SttCalls, b.SttCalls));
        Assert.Equal("gemini", (await f.TranslateAsync(s.Text.Trim(), "vi", "en", default)).Route);
        clock.Now += TimeSpan.FromSeconds(2);
        s = await f.TranscribeAsync([], RobotSettings.Default, [], default);
        Assert.Equal((2, 2), (a.SttCalls, b.SttCalls));
        Assert.Equal("openrouter", (await f.TranslateAsync(s.Text.Trim(), "vi", "en", default)).Route);
        await f.TranscribeAsync([], RobotSettings.Default, [], default);
        Assert.Equal((3, 2), (a.SttCalls, b.SttCalls));
    }

    [Fact]
    public async Task PrimaryOk_KeepsUsingPrimary()
    {
        var a = new Provider("openrouter");
        var b = new Provider("gemini");
        var f = Stt(a, b, new ManualClock());
        await f.TranscribeAsync([], RobotSettings.Default, [], default);
        await f.TranscribeAsync([], RobotSettings.Default, [], default);
        Assert.Equal((2, 0), (a.SttCalls, b.SttCalls));
    }

    [Fact]
    public async Task BothFail_ThrowsSecondaryError()
    {
        var a = new Provider("openrouter") { Fail = new InvalidOperationException("a") };
        var b = new Provider("gemini") { Fail = new InvalidOperationException("b") };
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => Stt(a, b).TranscribeAsync([], RobotSettings.Default, [], default));
        Assert.Equal("b", ex.Message);
    }

    [Fact]
    public async Task Tts_FallsBack_AndPassesCancellation()
    {
        var a = new Provider("openrouter") { Fail = new InvalidOperationException("down") };
        var b = new Provider("gemini");
        var tts = new FallbackTextToSpeech(a, b, NullLogger<FallbackTextToSpeech>.Instance);
        Assert.Equal("gemini", (await tts.SynthesizeAsync("x", "en", default)).Voice);
        var hang = new FallbackTextToSpeech(new Provider("openrouter") { Hang = true }, b, NullLogger<FallbackTextToSpeech>.Instance);
        using var cts = new CancellationTokenSource(100);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => hang.SynthesizeAsync("x", "en", cts.Token));
        Assert.Equal(1, b.TtsCalls);
    }

    [Fact]
    public async Task Tts_PrimaryFails_SkippedFor60s_ThenRetried()
    {
        var clock = new ManualClock();
        var a = new Provider("openrouter") { Fail = new InvalidOperationException("down") };
        var b = new Provider("gemini");
        var tts = new FallbackTextToSpeech(a, b, NullLogger<FallbackTextToSpeech>.Instance, clock);
        Assert.Equal("gemini", (await tts.SynthesizeAsync("x", "en", default)).Voice);
        a.Fail = null;
        clock.Now += TimeSpan.FromSeconds(59);
        Assert.Equal("gemini", (await tts.SynthesizeAsync("x", "en", default)).Voice);
        Assert.Equal((1, 2), (a.TtsCalls, b.TtsCalls));
        clock.Now += TimeSpan.FromSeconds(2);
        Assert.Equal("openrouter", (await tts.SynthesizeAsync("x", "en", default)).Voice);
        Assert.Equal("openrouter", (await tts.SynthesizeAsync("x", "en", default)).Voice);
        Assert.Equal((3, 2), (a.TtsCalls, b.TtsCalls));
    }

    sealed class FixedText(TextTranslation? result) : ITextInterpreter
    {
        public int Calls;

        public Task<TextTranslation> InterpretAsync(string text, RobotSettings settings,
            IReadOnlyList<TranslatorProxy.History.ContextTurn> history, CancellationToken ct)
        {
            Calls++;
            return result is null ? throw new HttpRequestException("down") : Task.FromResult(result);
        }
    }

    [Fact]
    public async Task TextInterpreter_PrimaryFails_UsesSecondary()
    {
        var primary = new FixedText(null);
        var secondary = new FixedText(new TextTranslation("vi", "Hello"));
        var f = new FallbackTextInterpreter(primary, secondary,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<FallbackTextInterpreter>.Instance);
        Assert.Equal(new TextTranslation("vi", "Hello"), await f.InterpretAsync("Xin chào", RobotSettings.Default, [], default));
        Assert.Equal((1, 1), (primary.Calls, secondary.Calls));
    }
}
