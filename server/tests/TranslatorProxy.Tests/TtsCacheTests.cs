using Microsoft.Extensions.Logging.Abstractions;
using TranslatorProxy.Audio;
using TranslatorProxy.History;
using TranslatorProxy.Pipeline;
using TranslatorProxy.Robots;

namespace TranslatorProxy.Tests;

public class TtsCacheTests
{
    sealed class VoiceTts(string? voice) : ITextToSpeech
    {
        public int Calls;
        public Task<TtsAudio> SynthesizeAsync(string text, string lang, CancellationToken ct)
        {
            Calls++;
            var pcm = new short[3200];
            for (int i = 0; i < pcm.Length; i++) pcm[i] = (short)(6000 * Math.Sin(2 * Math.PI * 300 * i / 16000.0));
            return Task.FromResult(new TtsAudio(pcm, Pcm.SampleRate, voice));
        }
    }

    sealed class FixedStt : ISpeechToText
    {
        public Task<SttResult> TranscribeAsync(short[] pcm, RobotSettings settings, IReadOnlyList<ContextTurn> history, CancellationToken ct) =>
            Task.FromResult(new SttResult("Xin chào", "vi"));
    }

    static (VoiceTts Tts, HistoryDb Db, TranslationPipeline Pipeline) Make(string? producedVoice, Func<string, string> voiceFor)
    {
        var db = new HistoryDb(Path.Combine(Path.GetTempPath(), $"tts-{Guid.NewGuid():N}.db"), NullLogger.Instance);
        var tts = new VoiceTts(producedVoice);
        var cache = new TtsCache(db, voiceFor, NullLogger<TtsCache>.Instance);
        var p = new TranslationPipeline(new PassthroughPreprocessor(), new FixedStt(), new MockTranslator(), tts, null, cache);
        return (tts, db, p);
    }

    static Task<PipelineResult> Run(TranslationPipeline p) => p.RunAsync(new short[16000], new RobotSettings("auto", false, 30), [], default);

    [Fact]
    public async Task SecondRun_UsesCache()
    {
        var (tts, db, p) = Make("Kore", _ => "Kore");
        await using var _ = db;
        var first = await Run(p);
        await db.FlushAsync();
        var second = await Run(p);
        Assert.Equal(1, tts.Calls);
        Assert.Equal(first.TtsPcm.Length, second.TtsPcm.Length);
    }

    [Fact]
    public async Task NullVoice_IsNotCached()
    {
        var (tts, db, p) = Make(null, _ => "Kore");
        await using var _ = db;
        await Run(p);
        await db.FlushAsync();
        await Run(p);
        Assert.Equal(2, tts.Calls);
    }

    [Fact]
    public async Task VoiceChange_Misses()
    {
        string voice = "Kore";
        var (tts, db, p) = Make("Kore", _ => voice);
        await using var _ = db;
        await Run(p);
        await db.FlushAsync();
        voice = "Puck";
        await Run(p);
        Assert.Equal(2, tts.Calls);
    }
}
