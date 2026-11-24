using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TranslatorProxy.Audio;
using TranslatorProxy.Pipeline;
using TranslatorProxy.Pipeline.Offline;
using TranslatorProxy.Robots;

namespace TranslatorProxy.Tests;

public class HybridSpeechTests
{
    sealed class ManualClock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 11, 22, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    sealed class FakeOffline : IOfflineSpeech
    {
        public SttResult? Stt = new("Xin chào", "vi");
        public bool SttThrows;
        public TimeSpan SttDelay;
        public int SttCalls, MtCalls, TtsCalls;
        public string? LastSttLang;

        public Task<SttResult> TranscribeAsync(short[] pcm, string? lang, CancellationToken ct)
        {
            SttCalls++;
            LastSttLang = lang;
            if (SttThrows) return Task.FromException<SttResult>(new HttpRequestException("sidecar down"));
            if (SttDelay > TimeSpan.Zero) return Task.Delay(SttDelay, CancellationToken.None).ContinueWith(_ => Stt!);
            return Task.FromResult(Stt!);
        }

        public Task<string> TranslateAsync(string text, string from, string to, CancellationToken ct)
        {
            MtCalls++;
            return Task.FromResult($"[nllb {from}->{to}] {text}");
        }

        public Task<short[]> SynthesizeAsync(string text, string lang, CancellationToken ct)
        {
            TtsCalls++;
            return Task.FromResult(new short[160]);
        }
    }

    sealed class FakeBook(params (string Vi, string En, double Score)[] rows) : IPhraseBook
    {
        public PhraseMatch? Find(string text, string lang) =>
            rows.Where(r => PhraseText.Normalize(lang == "en" ? r.En : r.Vi) == PhraseText.Normalize(text))
                .Select(r => new PhraseMatch(lang == "en" ? r.En : r.Vi, lang == "en" ? r.Vi : r.En, r.Score))
                .FirstOrDefault();
    }

    sealed class FakeOnline : ISpeechToText, ITranslator, ITextToSpeech
    {
        public SttResult Result = new("Một câu khác", "vi");
        public bool Throws, Hangs, TtsThrows, Instant, MtThrows;
        public int SttCalls, TtsCalls;
        public bool SawCancel;
        public string? LastTo;
        public IReadOnlyList<TranslatorProxy.History.ContextTurn>? SeenHistory;
        public readonly TaskCompletionSource Cancelled = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly System.Collections.Concurrent.ConcurrentBag<string> Drained = new();

        void MarkCancel()
        {
            SawCancel = true;
            Cancelled.TrySetResult();
        }

        public async Task<SttResult> TranscribeAsync(short[] pcm, RobotSettings settings, IReadOnlyList<TranslatorProxy.History.ContextTurn> history, CancellationToken ct)
        {
            SeenHistory = history;
            SttCalls++;
            if (Throws) throw new HttpRequestException("no internet");
            if (Hangs)
            {
                try { await Task.Delay(Timeout.Infinite, ct); }
                catch (OperationCanceledException) { MarkCancel(); throw; }
            }
            if (Instant) return Result;
            await Task.Delay(50, ct).ContinueWith(t => { if (t.IsCanceled) MarkCancel(); }, CancellationToken.None);
            ct.ThrowIfCancellationRequested();
            return Result;
        }

        public Task<Translation> TranslateAsync(string text, string from, string to, CancellationToken ct)
        {
            if (MtThrows) throw new HttpRequestException("mt down");
            LastTo = to;
            Drained.Add(text);
            return Task.FromResult(new Translation($"[gemini] {text}", "gemini"));
        }

        public Task<TtsAudio> SynthesizeAsync(string text, string lang, CancellationToken ct)
        {
            TtsCalls++;
            if (TtsThrows) throw new HttpRequestException("no internet");
            return Task.FromResult(new TtsAudio(new short[320], Pcm.SampleRate));
        }
    }

    sealed class ThrowingBook : IPhraseBook
    {
        public PhraseMatch? Find(string text, string lang) => throw new InvalidOperationException("corrupt db");
    }

    static IOptions<OfflineOptions> Opt() => Options.Create(new OfflineOptions { WhisperGraceSeconds = 0.2, GeminiTimeoutSeconds = 0.3, GeminiTtsTimeoutSeconds = 0.3, RetryOnlineSeconds = 30 });

    static HybridSpeechTranslator Make(FakeOffline off, IPhraseBook book, FakeOnline? on, OnlineGate gate, IPhraseBook? learned = null) =>
        new(off, book, on, on, gate, Opt(), NullLogger<HybridSpeechTranslator>.Instance, learned);

    static async Task<(SttResult Stt, string Translation)> Run(HybridSpeechTranslator h, string target = "en")
    {
        var s = await h.TranscribeAsync(new short[16000], RobotSettings.Default with { Target = target }, [], default);
        string text = s.Text.Trim();
        return (s, text.Length == 0 ? "" : (await h.TranslateAsync(text, s.Lang, Languages.Destination(s.Lang, target), default)).Text);
    }

    [Fact]
    public async Task DbHit_UsesDb_CancelsGemini_NoOfflineMt()
    {
        var off = new FakeOffline();
        var on = new FakeOnline { Hangs = true };
        var r = await Run(Make(off, new FakeBook(("Xin chào", "Hello", 1.0)), on, new OnlineGate(new ManualClock(), Opt())));
        Assert.Equal((new SttResult("Xin chào", "vi"), "Hello"), r);
        Assert.Equal(0, off.MtCalls);
        await on.Cancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, on.SttCalls);
        Assert.True(on.SawCancel);
    }

    [Fact]
    public async Task SlowOfflineStt_GeminiAnswered_ReturnsGeminiWithinGrace()
    {
        var off = new FakeOffline { SttDelay = TimeSpan.FromSeconds(5) };
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var r = await Run(Make(off, new FakeBook(("Xin chào", "Hello", 1.0)), new FakeOnline(), new OnlineGate(new ManualClock(), Opt())));
        Assert.Equal("[gemini] Một câu khác", r.Translation);
        Assert.InRange(sw.ElapsedMilliseconds, 0, 1500);
    }

    [Fact]
    public async Task OfflineSttWithinGrace_DbHit_UsesDb()
    {
        var off = new FakeOffline { SttDelay = TimeSpan.FromMilliseconds(120) };
        var r = await Run(Make(off, new FakeBook(("Xin chào", "Hello", 1.0)), new FakeOnline { Instant = true }, new OnlineGate(new ManualClock(), Opt())));
        Assert.Equal("Hello", r.Translation);
    }

    [Fact]
    public async Task PhraseBookThrows_TreatedAsMiss()
    {
        var r = await Run(Make(new FakeOffline(), new ThrowingBook(), null, new OnlineGate(new ManualClock(), Opt())));
        Assert.Equal("[nllb vi->en] Xin chào", r.Translation);
    }

    [Fact]
    public async Task DbHit_DrainsGeminiCache()
    {
        var on = new FakeOnline { Instant = true };
        var r = await Run(Make(new FakeOffline(), new FakeBook(("Xin chào", "Hello", 1.0)), on, new OnlineGate(new ManualClock(), Opt())));
        Assert.Equal("Hello", r.Translation);
        for (int i = 0; i < 50 && on.Drained.IsEmpty; i++) await Task.Delay(100);
        Assert.Contains("Một câu khác", on.Drained);
    }

    [Fact]
    public async Task DbHit_Fuzzy_UsesDb()
    {
        var off = new FakeOffline();
        var r = await Run(Make(off, new FakeBook(("Xin chào", "Hello", 0.93)), new FakeOnline(), new OnlineGate(new ManualClock(), Opt())));
        Assert.Equal("Hello", r.Translation);
        Assert.Equal(0, off.MtCalls);
    }

    [Fact]
    public async Task OnlineMtFails_KeepsGateUp_FallsBackToOfflineMtOnGeminiText()
    {
        var off = new FakeOffline();
        var gate = new OnlineGate(new ManualClock(), Opt());
        var r = await Run(Make(off, new FakeBook(), new FakeOnline { MtThrows = true }, gate));
        Assert.Equal((new SttResult("Một câu khác", "vi"), "[nllb vi->en] Một câu khác"), r);
        Assert.False(gate.IsDown);
    }

    [Fact]
    public async Task CallerCancellation_Propagates_GateStaysUp()
    {
        var gate = new OnlineGate(new ManualClock(), Opt());
        var h = Make(new FakeOffline(), new FakeBook(), new FakeOnline { Hangs = true }, gate);
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(80));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => h.TranscribeAsync(new short[10], RobotSettings.Default, [], cts.Token));
        Assert.False(gate.IsDown);
    }

    [Fact]
    public void Constructor_SttWithoutMt_Throws()
    {
        var on = new FakeOnline();
        Assert.Throws<ArgumentException>(() => new HybridSpeechTranslator(
            new FakeOffline(), new FakeBook(), on, null, new OnlineGate(new ManualClock(), Opt()), Opt(), NullLogger<HybridSpeechTranslator>.Instance));
    }

    [Fact]
    public async Task DbMiss_Online_UsesGemini()
    {
        var off = new FakeOffline();
        var r = await Run(Make(off, new FakeBook(), new FakeOnline(), new OnlineGate(new ManualClock(), Opt())));
        Assert.Equal((new SttResult("Một câu khác", "vi"), "[gemini] Một câu khác"), r);
        Assert.Equal(0, off.MtCalls);
    }

    [Fact]
    public async Task DbMiss_GeminiFails_UsesOfflineMt_AndGateGoesDown()
    {
        var off = new FakeOffline();
        var on = new FakeOnline { Throws = true };
        var gate = new OnlineGate(new ManualClock(), Opt());
        var r = await Run(Make(off, new FakeBook(), on, gate));
        Assert.Equal((new SttResult("Xin chào", "vi"), "[nllb vi->en] Xin chào"), r);
        Assert.True(gate.IsDown);
    }

    [Fact]
    public async Task DbMiss_GeminiTimesOut_UsesOfflineMt()
    {
        var off = new FakeOffline();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var r = await Run(Make(off, new FakeBook(), new FakeOnline { Hangs = true }, new OnlineGate(new ManualClock(), Opt())));
        Assert.Equal("[nllb vi->en] Xin chào", r.Translation);
        Assert.InRange(sw.ElapsedMilliseconds, 250, 3000);
    }

    [Fact]
    public async Task GateDown_SkipsGemini_UntilRetryTime()
    {
        var clock = new ManualClock();
        var gate = new OnlineGate(clock, Opt());
        gate.Failed();
        var on = new FakeOnline();
        var h = Make(new FakeOffline(), new FakeBook(), on, gate);
        Assert.Equal("[nllb vi->en] Xin chào", (await Run(h)).Translation);
        Assert.Equal(0, on.SttCalls);
        clock.Now += TimeSpan.FromSeconds(31);
        Assert.Equal("[gemini] Một câu khác", (await Run(h)).Translation);
        Assert.False(gate.IsDown);
    }

    [Fact]
    public async Task OfflineSttDown_FallsBackToGemini()
    {
        var r = await Run(Make(new FakeOffline { SttThrows = true }, new FakeBook(("Xin chào", "Hello", 1.0)), new FakeOnline(), new OnlineGate(new ManualClock(), Opt())));
        Assert.Equal("[gemini] Một câu khác", r.Translation);
    }

    [Fact]
    public async Task BothDown_Throws()
    {
        var h = Make(new FakeOffline { SttThrows = true }, new FakeBook(), new FakeOnline { Throws = true }, new OnlineGate(new ManualClock(), Opt()));
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => h.TranscribeAsync(new short[10], RobotSettings.Default, [], default));
        Assert.Equal("offline_stt_unavailable", ex.Message);
    }

    [Fact]
    public async Task NoGemini_FullyOffline()
    {
        var off = new FakeOffline { Stt = new SttResult("Good morning", "en") };
        var r = await Run(Make(off, new FakeBook(), null, new OnlineGate(new ManualClock(), Opt())));
        Assert.Equal("[nllb en->vi] Good morning", r.Translation);
    }

    [Fact]
    public async Task Tts_UsesGemini_ThenPiperOnFailure()
    {
        var off = new FakeOffline();
        var on = new FakeOnline();
        var gate = new OnlineGate(new ManualClock(), Opt());
        var tts = new HybridTextToSpeech(on, off, gate, Opt(), NullLogger<HybridTextToSpeech>.Instance);
        Assert.Equal(320, (await tts.SynthesizeAsync("hi", "en", default)).Pcm.Length);
        on.TtsThrows = true;
        var a = await tts.SynthesizeAsync("hi", "en", default);
        Assert.Equal((160, 16000), (a.Pcm.Length, a.SampleRate));
        Assert.True(gate.IsDown);
        await tts.SynthesizeAsync("hi", "en", default);
        Assert.Equal(2, on.TtsCalls);
    }

    static async Task<Translation> RouteOf(HybridSpeechTranslator h)
    {
        var s = await h.TranscribeAsync(new short[16000], RobotSettings.Default, [], default);
        return await h.TranslateAsync(s.Text.Trim(), s.Lang, Languages.Destination(s.Lang, "en"), default);
    }

    sealed class CountingBook(params (string Vi, string En, double Score)[] rows) : IPhraseBook
    {
        readonly FakeBook _book = new(rows);
        public int Calls;

        public PhraseMatch? Find(string text, string lang)
        {
            Calls++;
            return _book.Find(text, lang);
        }
    }

    [Fact]
    public async Task ForeignTarget_VietnameseSpeech_SkipsPhraseBooks_UsesOnlineToTarget()
    {
        var book = new CountingBook(("Xin chào", "Hello", 1.0));
        var learned = new LearnedBook(1.0);
        var on = new FakeOnline { Instant = true };
        var r = await Run(Make(new FakeOffline(), book, on, new OnlineGate(new ManualClock(), Opt()), learned), "ko");
        Assert.Equal("[gemini] Một câu khác", r.Translation);
        Assert.Equal("ko", on.LastTo);
        Assert.Equal(0, book.Calls);
    }

    [Fact]
    public async Task ForeignSource_OnlineMtFails_ThrowsUnsupported_NoOfflineMt()
    {
        var off = new FakeOffline();
        var on = new FakeOnline { Instant = true, MtThrows = true, Result = new SttResult("こんにちは", "ja") };
        var ex = await Assert.ThrowsAsync<NotSupportedException>(() =>
            Run(Make(off, new FakeBook(), on, new OnlineGate(new ManualClock(), Opt()))));
        Assert.Contains("ja", ex.Message);
        Assert.Contains("trực tuyến", ex.Message);
        Assert.Equal(0, off.MtCalls);
    }

    [Theory]
    [InlineData("en", "en")]
    [InlineData("ko", null)]
    public async Task ToVi_OfflineSttHint_OnlyForEnglishGuest(string target, string? expected)
    {
        var off = new FakeOffline();
        var h = Make(off, new FakeBook(), null, new OnlineGate(new ManualClock(), Opt()));
        await h.TranscribeAsync(new short[16000], new RobotSettings("to-vi", false, 10, target), [], default);
        Assert.Equal(expected, off.LastSttLang);
    }

    [Fact]
    public async Task ForeignTarget_EnglishSpeech_StillUsesPhraseBook()
    {
        var off = new FakeOffline { Stt = new SttResult("Good morning", "en") };
        var r = await Run(Make(off, new FakeBook(("Chào buổi sáng", "Good morning", 1.0)), new FakeOnline { Hangs = true },
            new OnlineGate(new ManualClock(), Opt())), "ko");
        Assert.Equal("Chào buổi sáng", r.Translation);
    }

    [Fact]
    public async Task ForeignTarget_OfflineOnly_ThrowsUnsupported()
    {
        var off = new FakeOffline();
        var learned = new LearnedBook(1.0);
        var ex = await Assert.ThrowsAsync<NotSupportedException>(() =>
            Run(Make(off, new FakeBook(), null, new OnlineGate(new ManualClock(), Opt()), learned), "ko"));
        Assert.Equal("ngôn ngữ ko chưa hỗ trợ ở chế độ này", ex.Message);
        Assert.Equal(0, off.MtCalls);
        Assert.Equal(0, learned.Calls);
    }

    [Fact]
    public async Task Tts_ForeignLang_NoPiperFallback()
    {
        var off = new FakeOffline();
        var tts = new HybridTextToSpeech(new FakeOnline { TtsThrows = true }, off, new OnlineGate(new ManualClock(), Opt()), Opt(),
            NullLogger<HybridTextToSpeech>.Instance);
        await Assert.ThrowsAsync<NotSupportedException>(() => tts.SynthesizeAsync("안녕하세요", "ko", default));
        Assert.Equal(0, off.TtsCalls);
    }

    [Fact]
    public async Task Routes_NameDbGeminiAndOffline()
    {
        var gate = () => new OnlineGate(new ManualClock(), Opt());
        Assert.Equal("db-exact", (await RouteOf(Make(new FakeOffline(), new FakeBook(("Xin chào", "Hello", 1.0)), new FakeOnline { Hangs = true }, gate()))).Route);
        Assert.Equal("db-fuzzy", (await RouteOf(Make(new FakeOffline(), new FakeBook(("Xin chào", "Hello", 0.93)), new FakeOnline { Hangs = true }, gate()))).Route);
        Assert.Equal("gemini", (await RouteOf(Make(new FakeOffline(), new FakeBook(), new FakeOnline { Instant = true }, gate()))).Route);
        Assert.Equal("offline-mt", (await RouteOf(Make(new FakeOffline(), new FakeBook(), new FakeOnline { Throws = true }, gate()))).Route);
    }

    [Fact]
    public async Task History_IsPassedToGemini()
    {
        var on = new FakeOnline { Instant = true };
        TranslatorProxy.History.ContextTurn[] history = [new("vi", "a", "en", "b")];
        await Make(new FakeOffline(), new FakeBook(), on, new OnlineGate(new ManualClock(), Opt()))
            .TranscribeAsync(new short[16000], RobotSettings.Default, history, default);
        Assert.Same(history, on.SeenHistory);
    }

    sealed class LearnedBook(double score) : IPhraseBook
    {
        public int Calls;
        public PhraseMatch? Find(string text, string lang)
        {
            Calls++;
            return new(text, "Learned answer", score);
        }
    }

    [Fact]
    public async Task LearnedPairs_AnswerWhenGeminiFailsOrIsUnavailable()
    {
        var gate = () => new OnlineGate(new ManualClock(), Opt());
        Assert.Equal(new Translation("Learned answer", "learned-exact"),
            await RouteOf(Make(new FakeOffline(), new FakeBook(), new FakeOnline { Throws = true }, gate(), new LearnedBook(1.0))));
        Assert.Equal(new Translation("Learned answer", "learned-fuzzy"),
            await RouteOf(Make(new FakeOffline(), new FakeBook(), new FakeOnline { Hangs = true }, gate(), new LearnedBook(0.92))));
        Assert.Equal(new Translation("Learned answer", "learned-exact"),
            await RouteOf(Make(new FakeOffline(), new FakeBook(), null, gate(), new LearnedBook(1.0))));
        var down = gate();
        down.Failed();
        Assert.True(down.IsDown);
        var on = new FakeOnline { Instant = true };
        Assert.Equal(new Translation("Learned answer", "learned-fuzzy"),
            await RouteOf(Make(new FakeOffline(), new FakeBook(), on, down, new LearnedBook(0.92))));
        Assert.Equal(0, on.SttCalls);
    }

    [Fact]
    public async Task LearnedPairs_NotUsed_WhenGeminiSucceeds()
    {
        var learned = new LearnedBook(1.0);
        var r = await RouteOf(Make(new FakeOffline(), new FakeBook(), new FakeOnline { Instant = true },
            new OnlineGate(new ManualClock(), Opt()), learned));
        Assert.Equal("gemini", r.Route);
        Assert.Equal(0, learned.Calls);
    }

    [Fact]
    public async Task MainDb_WinsBeforeLearned()
    {
        var learned = new LearnedBook(1.0);
        var r = await RouteOf(Make(new FakeOffline(), new FakeBook(("Xin chào", "Hello", 1.0)), new FakeOnline { Throws = true },
            new OnlineGate(new ManualClock(), Opt()), learned));
        Assert.Equal(new Translation("Hello", "db-exact"), r);
        Assert.Equal(0, learned.Calls);
    }

    [Fact]
    public async Task LearnedMissOrError_FallsBackToOfflineMt()
    {
        var gate = () => new OnlineGate(new ManualClock(), Opt());
        Assert.Equal("offline-mt", (await RouteOf(Make(new FakeOffline(), new FakeBook(), new FakeOnline { Throws = true }, gate(), new FakeBook()))).Route);
        Assert.Equal("offline-mt", (await RouteOf(Make(new FakeOffline(), new FakeBook(), new FakeOnline { Throws = true }, gate(), new ThrowingBook()))).Route);
    }
}
