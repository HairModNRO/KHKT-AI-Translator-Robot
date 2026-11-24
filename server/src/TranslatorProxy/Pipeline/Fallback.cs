using System.Collections.Concurrent;
using TranslatorProxy.History;
using TranslatorProxy.Robots;

namespace TranslatorProxy.Pipeline;

sealed class PrimarySkip(TimeProvider clock, ILogger log, string name)
{
    static readonly TimeSpan Window = TimeSpan.FromSeconds(60);
    long _untilTicks;
    int _skipping;

    public bool Active
    {
        get
        {
            if (clock.GetUtcNow().UtcTicks < Interlocked.Read(ref _untilTicks)) return true;
            if (Interlocked.Exchange(ref _skipping, 0) == 1)
                log.LogInformation("{Name}: het {Seconds} s bo qua -> thu lai nha cung cap chinh", name, Window.TotalSeconds);
            return false;
        }
    }

    public void Failed(Exception ex)
    {
        log.LogWarning("{Name} chinh loi ({Type}: {Message}) -> dung du phong", name, ex.GetType().Name, ex.Message);
        if (ex is OperationCanceledException) return;
        Interlocked.Exchange(ref _untilTicks, (clock.GetUtcNow() + Window).UtcTicks);
        if (Interlocked.Exchange(ref _skipping, 1) == 0)
            log.LogWarning("{Name}: bo qua nha cung cap chinh {Seconds} s", name, Window.TotalSeconds);
    }
}

public sealed class FallbackSpeechTranslator(
    ISpeechToText primaryStt,
    ITranslator primaryMt,
    ISpeechToText secondaryStt,
    ITranslator secondaryMt,
    ILogger<FallbackSpeechTranslator> log,
    TimeProvider? clock = null) : ISpeechToText, ITranslator
{
    readonly ConcurrentDictionary<string, ITranslator> _owner = new();
    readonly PrimarySkip _skip = new(clock ?? TimeProvider.System, log, "Nha cung cap");

    public async Task<SttResult> TranscribeAsync(short[] pcm, RobotSettings settings, IReadOnlyList<ContextTurn> history, CancellationToken ct)
    {
        if (!_skip.Active)
        {
            try
            {
                return Remember(await primaryStt.TranscribeAsync(pcm, settings, history, ct), primaryMt);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                _skip.Failed(ex);
            }
        }
        return Remember(await secondaryStt.TranscribeAsync(pcm, settings, history, ct), secondaryMt);
    }

    SttResult Remember(SttResult r, ITranslator mt)
    {
        string key = r.Text.Trim();
        if (key.Length > 0) _owner[key] = mt;
        return r;
    }

    public Task<Translation> TranslateAsync(string text, string from, string to, CancellationToken ct) =>
        (_owner.TryRemove(text, out var mt) ? mt : primaryMt).TranslateAsync(text, from, to, ct);
}

public sealed class FallbackTextToSpeech(ITextToSpeech primary, ITextToSpeech secondary, ILogger<FallbackTextToSpeech> log, TimeProvider? clock = null)
    : ITextToSpeech
{
    readonly PrimarySkip _skip = new(clock ?? TimeProvider.System, log, "TTS");

    public async Task<TtsAudio> SynthesizeAsync(string text, string lang, CancellationToken ct)
    {
        if (!_skip.Active)
        {
            try
            {
                return await primary.SynthesizeAsync(text, lang, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                _skip.Failed(ex);
            }
        }
        return await secondary.SynthesizeAsync(text, lang, ct);
    }
}

public sealed class FallbackTextInterpreter(ITextInterpreter primary, ITextInterpreter secondary, ILogger<FallbackTextInterpreter> log)
    : ITextInterpreter
{
    public async Task<TextTranslation> InterpretAsync(string text, RobotSettings settings, IReadOnlyList<ContextTurn> history, CancellationToken ct)
    {
        try
        {
            return await primary.InterpretAsync(text, settings, history, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            log.LogWarning("Dich chu chinh loi ({Type}: {Message}) -> dung du phong", ex.GetType().Name, ex.Message);
            return await secondary.InterpretAsync(text, settings, history, ct);
        }
    }
}
