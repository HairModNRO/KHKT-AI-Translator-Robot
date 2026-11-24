using System.Text.RegularExpressions;
using TranslatorProxy.Audio;
using TranslatorProxy.History;
using TranslatorProxy.Robots;

namespace TranslatorProxy.Pipeline;

public sealed class PassthroughPreprocessor : IAudioPreprocessor
{
    public PreprocessResult Process(short[] pcm, bool denoise)
    {
        int ms = Pcm.DurationMs(pcm.Length);
        return new(pcm, new AudioStats(ms, ms, 0, 0, 0, -120, 0, false));
    }
}

public sealed class MockSpeechToText : ISpeechToText
{
    public Task<SttResult> TranscribeAsync(short[] pcm, RobotSettings settings, IReadOnlyList<ContextTurn> history, CancellationToken ct)
    {
        int ms = Pcm.DurationMs(pcm.Length);
        string detected = settings.Direction == "pair" && settings.PairA == "en" ? "en" : "vi";
        string text = detected == "en"
            ? $"Hello, this is a test sentence ({ms} ms)"
            : $"Xin chào, đây là câu thử ({ms} ms)";
        return Task.FromResult(new SttResult(text, detected));
    }
}

public sealed class MockTranslator : ITranslator
{
    public Task<Translation> TranslateAsync(string text, string from, string to, CancellationToken ct)
    {
        Languages.RequireViEn(to);
        return Task.FromResult(new Translation($"[{to.ToUpperInvariant()}] {text}", "mock"));
    }
}

public sealed class MockTextToSpeech : ITextToSpeech
{
    public const int BeepSamples = 2400;
    public const int GapSamples = 1600;
    const double Hz = 880;
    const double Amplitude = 0.3;

    public Task<TtsAudio> SynthesizeAsync(string text, string lang, CancellationToken ct)
    {
        Languages.RequireViEn(lang);
        int words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
        var pcm = new short[words * (BeepSamples + GapSamples)];
        for (int w = 0; w < words; w++)
        {
            int start = w * (BeepSamples + GapSamples);
            for (int i = 0; i < BeepSamples; i++)
                pcm[start + i] = (short)(Amplitude * short.MaxValue * Math.Sin(2 * Math.PI * Hz * i / Pcm.SampleRate));
        }
        return Task.FromResult(new TtsAudio(pcm, Pcm.SampleRate));
    }
}

public sealed partial class MockTextInterpreter : ITextInterpreter
{
    [GeneratedRegex("[ăâđêôơưàáảãạằắẳẵặầấẩẫậèéẻẽẹềếểễệìíỉĩịòóỏõọồốổỗộờớởỡợùúủũụừứửữựỳýỷỹỵ]", RegexOptions.IgnoreCase)]
    private static partial Regex Vietnamese();

    public Task<TextTranslation> InterpretAsync(string text, RobotSettings settings, IReadOnlyList<ContextTurn> history, CancellationToken ct)
    {
        string lang = Vietnamese().IsMatch(text) ? "vi" : "en";
        string to = settings.Destination(lang);
        Languages.RequireViEn(to);
        return Task.FromResult(new TextTranslation(lang, $"[{to.ToUpperInvariant()}] {text}"));
    }
}

public sealed class NoTextInterpreter : ITextInterpreter
{
    public Task<TextTranslation> InterpretAsync(string text, RobotSettings settings, IReadOnlyList<ContextTurn> history, CancellationToken ct) =>
        throw new InvalidOperationException("text_needs_gemini_or_openrouter");
}
