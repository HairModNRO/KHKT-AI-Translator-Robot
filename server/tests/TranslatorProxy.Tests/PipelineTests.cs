using TranslatorProxy.Pipeline;
using TranslatorProxy.Robots;

namespace TranslatorProxy.Tests;

public class MockProviderTests
{
    [Theory]
    [InlineData("vi", "Xin chào, đây là câu thử (1000 ms)", "vi")]
    [InlineData("en", "Hello, this is a test sentence (1000 ms)", "en")]
    [InlineData(null, "Xin chào, đây là câu thử (1000 ms)", "vi")]
    public async Task Stt_ReturnsSampleSentenceWithDuration(string? lang, string expected, string expectedLang)
    {
        var r = await new MockSpeechToText().TranscribeAsync(new short[16000], lang, [], default);
        Assert.Equal(new SttResult(expected, expectedLang), r);
    }

    [Theory]
    [InlineData("vi", "en", "[EN] abc")]
    [InlineData("en", "vi", "[VI] abc")]
    public async Task Translator_PrefixesTargetLang(string from, string to, string expected) =>
        Assert.Equal(new Translation(expected, "mock"), await new MockTranslator().TranslateAsync("abc", from, to, default));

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
        public Task<SttResult> TranscribeAsync(short[] pcm, string? l, IReadOnlyList<TranslatorProxy.History.ContextTurn> history, CancellationToken ct) =>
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
        public Task<SttResult> TranscribeAsync(short[] pcm, string? l, IReadOnlyList<TranslatorProxy.History.ContextTurn> history, CancellationToken ct)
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
        public Task<SttResult> TranscribeAsync(short[] pcm, string? lang, IReadOnlyList<TranslatorProxy.History.ContextTurn> history, CancellationToken ct) { Calls++; return Task.FromResult(new SttResult(Text, "vi")); }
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
