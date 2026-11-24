using TranslatorProxy.Pipeline;
using TranslatorProxy.Robots;

namespace TranslatorProxy.Tests;

public class MockProviderTests
{
    public static TheoryData<RobotSettings, string, string> MockSttCases => new()
    {
        { new RobotSettings("from-vi", false, 100), "Xin chào, đây là câu thử (1000 ms)", "vi" },
        { new RobotSettings("pair", false, 100, "en", "en", "vi"), "Hello, this is a test sentence (1000 ms)", "en" },
        { new RobotSettings("auto", false, 100), "Xin chào, đây là câu thử (1000 ms)", "vi" },
    };

    [Theory]
    [MemberData(nameof(MockSttCases))]
    public async Task Stt_ReturnsSampleSentenceWithDuration(RobotSettings settings, string expected, string expectedLang)
    {
        var r = await new MockSpeechToText().TranscribeAsync(new short[16000], settings, [], default);
        Assert.Equal(new SttResult(expected, expectedLang), r);
    }

    [Theory]
    [InlineData("vi", "en", "[EN] abc")]
    [InlineData("en", "vi", "[VI] abc")]
    public async Task Translator_PrefixesTargetLang(string from, string to, string expected) =>
        Assert.Equal(new Translation(expected, "mock"), await new MockTranslator().TranslateAsync("abc", from, to, default));

    [Fact]
    public async Task LegacyProviders_RejectForeignLanguages()
    {
        var mt = await Assert.ThrowsAsync<NotSupportedException>(() => new MockTranslator().TranslateAsync("abc", "vi", "ko", default));
        Assert.Equal("ngôn ngữ ko chưa hỗ trợ ở chế độ này", mt.Message);
        await Assert.ThrowsAsync<NotSupportedException>(() => new MockTextToSpeech().SynthesizeAsync("abc", "ja", default));
        var azure = new TranslatorProxy.Pipeline.Azure.AzureSpeechTranslator(
            Microsoft.Extensions.Options.Options.Create(new TranslatorProxy.Pipeline.Azure.AzureOptions()),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<TranslatorProxy.Pipeline.Azure.AzureSpeechTranslator>.Instance);
        await Assert.ThrowsAsync<NotSupportedException>(() => azure.TranslateAsync("abc", "vi", "ko", default));
    }

    [Fact]
    public async Task Tts_BeepPerWord_ThenSilence()
    {
        var pcm = (await new MockTextToSpeech().SynthesizeAsync("a  b c", "en", default)).Pcm;
        Assert.Equal(3 * 4000, pcm.Length);
        int peak = pcm.Take(2400).Max(s => Math.Abs((int)s));
        Assert.InRange(peak, 9000, 9831);
        Assert.All(pcm.Skip(2400).Take(1600), s => Assert.Equal(0, s));
    }
}

public class TranslationPipelineTests
{
    sealed class SpyPreprocessor : IAudioPreprocessor
    {
        public bool? Denoise;
        public PreprocessResult Process(short[] pcm, bool denoise) { Denoise = denoise; return new PassthroughPreprocessor().Process(pcm, denoise); }
    }

    [Fact]
    public async Task Run_ViEn_ChainsAllSteps()
    {
        var spy = new SpyPreprocessor();
        var pipeline = new TranslationPipeline(spy, new MockSpeechToText(), new MockTranslator(), new MockTextToSpeech());

        var r = await pipeline.RunAsync(new short[16000], new RobotSettings("vi-en", true, 30), [], default);

        Assert.True(spy.Denoise);
        Assert.Equal("Xin chào, đây là câu thử (1000 ms)", r.SourceText);
        Assert.Equal("[EN] Xin chào, đây là câu thử (1000 ms)", r.TranslatedText);
        Assert.Equal(9 * 4000, r.TtsPcm.Length);
    }

    sealed class EnglishStt(string lang = "en") : ISpeechToText
    {
        public Task<SttResult> TranscribeAsync(short[] pcm, RobotSettings settings, IReadOnlyList<TranslatorProxy.History.ContextTurn> history, CancellationToken ct) =>
            Task.FromResult(new SttResult("Hello there", lang));
    }

    [Fact]
    public async Task Run_Auto_RegionalCode_IsNormalized()
    {
        var pipeline = new TranslationPipeline(new SpyPreprocessor(), new EnglishStt("en-US"), new MockTranslator(), new MockTextToSpeech());

        var r = await pipeline.RunAsync(new short[16000], new RobotSettings("auto", false, 30), [], default);

        Assert.Equal(("en", "vi"), (r.SourceLang, r.TargetLang));
    }

    [Fact]
    public async Task Run_Auto_DetectedEnglish_TranslatesToVietnamese()
    {
        var pipeline = new TranslationPipeline(new SpyPreprocessor(), new EnglishStt(), new MockTranslator(), new MockTextToSpeech());

        var r = await pipeline.RunAsync(new short[16000], new RobotSettings("auto", false, 30), [], default);

        Assert.Equal(("en", "vi"), (r.SourceLang, r.TargetLang));
        Assert.Equal("[VI] Hello there", r.TranslatedText);
    }
}

public class PipelineHistoryTests
{
    sealed class HistorySpyStt : ISpeechToText
    {
        public IReadOnlyList<TranslatorProxy.History.ContextTurn>? Seen;
        public Task<SttResult> TranscribeAsync(short[] pcm, RobotSettings settings, IReadOnlyList<TranslatorProxy.History.ContextTurn> history, CancellationToken ct)
        {
            Seen = history;
            return Task.FromResult(new SttResult("Xin chào", "vi"));
        }
    }

    [Fact]
    public async Task Run_PassesHistoryToStt_AndReportsRoute()
    {
        var stt = new HistorySpyStt();
        TranslatorProxy.History.ContextTurn[] history = [new("vi", "a", "en", "b")];
        var pipeline = new TranslationPipeline(new PassthroughPreprocessor(), stt, new MockTranslator(), new MockTextToSpeech());
        var r = await pipeline.RunAsync(new short[16000], new RobotSettings("auto", false, 30), history, default);
        Assert.Same(history, stt.Seen);
        Assert.Equal("mock", r.Route);
    }
}

public class PipelineGateTests
{
    sealed class CountingStt : ISpeechToText
    {
        public int Calls;
        public string Text = "Xin chào";
        public Task<SttResult> TranscribeAsync(short[] pcm, RobotSettings settings, IReadOnlyList<TranslatorProxy.History.ContextTurn> history, CancellationToken ct) { Calls++; return Task.FromResult(new SttResult(Text, "vi")); }
    }

    sealed class Tts24k : ITextToSpeech
    {
        public Task<TtsAudio> SynthesizeAsync(string text, string lang, CancellationToken ct) => Task.FromResult(new TtsAudio(new short[2400], 24000));
    }

    static SpeechPreprocessor Pre() => new(Microsoft.Extensions.Options.Options.Create(new TranslatorProxy.Audio.AudioOptions()));

    [Fact]
    public async Task Silence_SkipsStt_AndReturnsNoSpeech()
    {
        var stt = new CountingStt();
        var r = await new TranslationPipeline(Pre(), stt, new MockTranslator(), new MockTextToSpeech())
            .RunAsync(new short[16000], new RobotSettings("auto", false, 30), [], default);
        Assert.True(r.NoSpeech);
        Assert.Equal(0, stt.Calls);
        Assert.Empty(r.TtsPcm);
    }

    [Fact]
    public async Task EmptyTranscript_SkipsTranslateAndTts()
    {
        var stt = new CountingStt { Text = "  " };
        var r = await new TranslationPipeline(new PassthroughPreprocessor(), stt, new MockTranslator(), new MockTextToSpeech())
            .RunAsync(new short[16000], new RobotSettings("auto", false, 30), [], default);
        Assert.True(r.NoSpeech);
        Assert.Empty(r.TtsPcm);
    }

    [Fact]
    public async Task TtsAtWrongRate_Throws()
    {
        var p = new TranslationPipeline(new PassthroughPreprocessor(), new CountingStt(), new MockTranslator(), new Tts24k());
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => p.RunAsync(new short[16000], new RobotSettings("auto", false, 30), [], default));
        Assert.Equal("tts_rate_24000", ex.Message);
    }

    [Fact]
    public void SpeakerConditioner_RemovesBass_NormalisesPeak()
    {
        var pcm = Enumerable.Range(0, 16000).Select(i => (short)(8000 * Math.Sin(2 * Math.PI * 80 * i / 16000.0) + 8000 * Math.Sin(2 * Math.PI * 1000 * i / 16000.0))).ToArray();
        var y = TranslatorProxy.Audio.SpeakerConditioner.Process(pcm);
        Assert.InRange(y.Max(s => Math.Abs((int)s)), 28500, 29300);
        var x = TranslatorProxy.Audio.Dsp.ToFloat(y.AsSpan(8000, 4000));
        double lf = 0; for (int i = 0; i < x.Length; i++) lf += x[i] * Math.Sin(2 * Math.PI * 80 * (i + 8000) / 16000.0);
        double hf = 0; for (int i = 0; i < x.Length; i++) hf += x[i] * Math.Sin(2 * Math.PI * 1000 * (i + 8000) / 16000.0);
        Assert.True(Math.Abs(lf) < Math.Abs(hf) / 10);
    }
}

public class PipelineTargetTests
{
    sealed class FixedStt(string text, string lang) : ISpeechToText
    {
        public Task<SttResult> TranscribeAsync(short[] pcm, RobotSettings settings, IReadOnlyList<TranslatorProxy.History.ContextTurn> history, CancellationToken ct) =>
            Task.FromResult(new SttResult(text, lang));
    }

    sealed class SpyMt : ITranslator
    {
        public (string From, string To)? Seen;

        public Task<Translation> TranslateAsync(string text, string from, string to, CancellationToken ct)
        {
            Seen = (from, to);
            return Task.FromResult(new Translation($"[{to}] {text}", "spy"));
        }
    }

    sealed class AnyTts : ITextToSpeech
    {
        public Task<TtsAudio> SynthesizeAsync(string text, string lang, CancellationToken ct) =>
            Task.FromResult(new TtsAudio(new short[1600], TranslatorProxy.Audio.Pcm.SampleRate));
    }

    static readonly RobotSettings Korean = new("from-vi", false, 30, "ko");

    static Task<PipelineResult> Run(string text, string lang, SpyMt mt) =>
        new TranslationPipeline(new PassthroughPreprocessor(), new FixedStt(text, lang), mt, new AnyTts())
            .RunAsync(new short[16000], Korean, [], default);

    [Fact]
    public async Task VietnameseSpeech_GoesToGuestLanguage()
    {
        var mt = new SpyMt();
        var r = await Run("Xin chào", "vi", mt);
        Assert.Equal(("vi", "ko"), (r.SourceLang, r.TargetLang));
        Assert.Equal(("vi", "ko"), mt.Seen);
        Assert.Equal("[ko] Xin chào", r.TranslatedText);
    }

    [Fact]
    public async Task ForeignSpeech_GoesToVietnamese()
    {
        var mt = new SpyMt();
        var r = await Run("こんにちは", "ja", mt);
        Assert.Equal(("ja", "vi"), (r.SourceLang, r.TargetLang));
        Assert.Equal(("ja", "vi"), mt.Seen);
    }

    [Fact]
    public async Task InvalidCode_IsUnd_GoesToVietnamese()
    {
        var r = await Run("??", "Japanese", new SpyMt());
        Assert.Equal(("und", "vi"), (r.SourceLang, r.TargetLang));
    }

    [Theory]
    [InlineData("ko", "ja")]
    [InlineData("ja", "ko")]
    [InlineData("vi", "ko")]
    public async Task Pair_TranslatesBetweenTheTwo_ThirdGoesToFirst(string source, string expected)
    {
        var mt = new SpyMt();
        var r = await new TranslationPipeline(new PassthroughPreprocessor(), new FixedStt("x", source), mt, new AnyTts())
            .RunAsync(new short[16000], new RobotSettings("pair", false, 30, "en", "ko", "ja"), [], default);
        Assert.Equal((source, expected), (r.SourceLang, r.TargetLang));
        Assert.Equal((source, expected), mt.Seen);
    }

    [Fact]
    public async Task Silence_FromVi_ReportsGuestTarget()
    {
        var pre = new SpeechPreprocessor(Microsoft.Extensions.Options.Options.Create(new TranslatorProxy.Audio.AudioOptions()));
        var r = await new TranslationPipeline(pre, new FixedStt("x", "vi"), new SpyMt(), new AnyTts())
            .RunAsync(new short[16000], new RobotSettings("from-vi", false, 30, "ko"), [], default);
        Assert.True(r.NoSpeech);
        Assert.Equal(("vi", "ko"), (r.SourceLang, r.TargetLang));
    }
}
