using TranslatorProxy.History;
using TranslatorProxy.Robots;

namespace TranslatorProxy.Pipeline;

public sealed record AudioStats(int InputMs, int SpeechMs, double PeakDbfs, double ClippedPct,
    int DeclippedRuns, double NoiseFloorDbfs, double GainDb, bool Denoised)
{
    public bool NoSpeech => SpeechMs == 0;
}

public sealed record PreprocessResult(short[] Pcm, AudioStats Stats);

public interface IAudioPreprocessor
{
    PreprocessResult Process(short[] pcm, bool denoise);
}

public sealed record SttResult(string Text, string Lang, double? Cost = null);

public interface ISpeechToText
{
    Task<SttResult> TranscribeAsync(short[] pcm, RobotSettings settings, IReadOnlyList<ContextTurn> history, CancellationToken ct);
}

public sealed record Translation(string Text, string Route);

public interface ITranslator
{
    Task<Translation> TranslateAsync(string text, string from, string to, CancellationToken ct);
}

public sealed record TtsAudio(short[] Pcm, int SampleRate, string? Voice = null);

public interface ITextToSpeech
{
    Task<TtsAudio> SynthesizeAsync(string text, string lang, CancellationToken ct);
}

public sealed record StageTimes(int PreMs, int SttMs, int MtMs, int TtsMs);

public sealed record PipelineResult(string SourceLang, string TargetLang, string SourceText, string TranslatedText,
    short[] TtsPcm, short[] CleanPcm, AudioStats Audio, StageTimes Times, string Route = "", double? Cost = null)
{
    public bool NoSpeech => SourceText.Length == 0;
}

public sealed record TextTranslation(string Lang, string Translation);

public interface ITextInterpreter
{
    Task<TextTranslation> InterpretAsync(string text, RobotSettings settings, IReadOnlyList<ContextTurn> history, CancellationToken ct);
}
