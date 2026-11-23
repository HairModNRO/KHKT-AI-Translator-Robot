using System.Diagnostics;
using Microsoft.Extensions.Options;
using TranslatorProxy.Audio;
using TranslatorProxy.History;
using TranslatorProxy.Robots;

namespace TranslatorProxy.Pipeline;

public sealed class TranslationPipeline(
    IAudioPreprocessor preprocessor,
    ISpeechToText stt,
    ITranslator translator,
    ITextToSpeech tts,
    IOptions<AudioOptions>? audioOptions = null,
    TtsCache? ttsCache = null)
{
    readonly double _ttsSpeed = audioOptions?.Value.TtsSpeed ?? 1.0;

    public async Task<PipelineResult> RunAsync(short[] pcm, RobotSettings settings, IReadOnlyList<ContextTurn> history, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var pre = preprocessor.Process(pcm, settings.Denoise);
        int preMs = Lap(sw);
        string forced = settings.ForcedSourceLang ?? "vi";
        if (pre.Stats.NoSpeech)
            return new(forced, RobotSettings.OtherLang(forced), "", "", [], pre.Pcm, pre.Stats, new(preMs, 0, 0, 0));

        var source = await stt.TranscribeAsync(pre.Pcm, settings.ForcedSourceLang, history, ct);
        int sttMs = Lap(sw);
        var lang = source.Lang.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? "en" : "vi";
        var target = RobotSettings.OtherLang(lang);
        string text = source.Text.Trim();
        if (text.Length == 0)
            return new(lang, target, "", "", [], pre.Pcm, pre.Stats, new(preMs, sttMs, 0, 0));

        var translation = await translator.TranslateAsync(text, lang, target, ct);
        string translated = translation.Text;
        int mtMs = Lap(sw);
        var audio = ttsCache?.TryGet(translated, target);
        if (audio is null)
        {
            audio = await tts.SynthesizeAsync(translated, target, ct);
            ttsCache?.Put(translated, target, audio);
        }
        if (audio.SampleRate != Pcm.SampleRate)
            throw new InvalidOperationException($"tts_rate_{audio.SampleRate}");
        var speaker = SpeakerConditioner.Process(Dsp.TimeStretch(audio.Pcm, _ttsSpeed));
        return new(lang, target, text, translated, speaker, pre.Pcm, pre.Stats, new(preMs, sttMs, mtMs, Lap(sw)), translation.Route, source.Cost);
    }

    static int Lap(Stopwatch sw)
    {
        int ms = (int)sw.ElapsedMilliseconds;
        sw.Restart();
        return ms;
    }
}
