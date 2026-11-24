using System.Collections.Concurrent;
using System.Globalization;
using Microsoft.Extensions.Options;
using TranslatorProxy.Audio;
using TranslatorProxy.History;
using TranslatorProxy.Robots;

namespace TranslatorProxy.Pipeline.Offline;

public sealed class HybridSpeechTranslator(
    IOfflineSpeech offline,
    IPhraseBook phrases,
    ISpeechToText? onlineStt,
    ITranslator? onlineMt,
    OnlineGate gate,
    IOptions<OfflineOptions> options,
    ILogger<HybridSpeechTranslator> log,
    IPhraseBook? learned = null) : ISpeechToText, ITranslator
{
    readonly OfflineOptions _o = options.Value;
    readonly ConcurrentDictionary<(string Text, string Lang), Translation> _answers = new();
    readonly ITranslator? _mt = onlineStt is not null && onlineMt is null
        ? throw new ArgumentException("onlineMt is required when onlineStt is set", nameof(onlineMt))
        : onlineMt;

    public async Task<SttResult> TranscribeAsync(short[] pcm, RobotSettings settings, IReadOnlyList<ContextTurn> history, CancellationToken ct)
    {
        using var onlineCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        onlineCts.CancelAfter(TimeSpan.FromSeconds(_o.GeminiTimeoutSeconds));
        var onlineToken = onlineCts.Token;
        Task<SttResult>? online = onlineStt is not null && !gate.IsDown
            ? Task.Run(() => onlineStt.TranscribeAsync(pcm, settings, history, onlineToken), CancellationToken.None)
            : null;

        try
        {
            var offlineTask = Task.Run(() => offline.TranscribeAsync(pcm, settings.ViEnSourceLang, ct), CancellationToken.None);
            if (online is not null)
            {
                await Task.WhenAny(offlineTask, online);
                if (!offlineTask.IsCompleted && online.IsCompletedSuccessfully)
                    await Task.WhenAny(offlineTask, Task.Delay(TimeSpan.FromSeconds(_o.WhisperGraceSeconds), ct));
            }

            SttResult? local = null;
            if (offlineTask.IsCompleted || online is null || !online.IsCompletedSuccessfully)
            {
                try
                {
                    local = await offlineTask;
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    log.LogWarning("Offline STT loi: {Message}", ex.Message);
                }
            }
            else
            {
                Observe(offlineTask);
                log.LogInformation("Offline STT cham, dung Gemini");
            }

            string localText = local?.Text.Trim() ?? "";
            bool books = local is not null && Languages.IsViEn(local.Lang, Languages.Destination(local.Lang, settings.Target));
            if (books && Lookup(phrases, "Tra DB cau loi", localText, local!.Lang) is { } hit)
            {
                onlineCts.Cancel();
                if (online is not null && _mt is not null) Drain(online, _mt, settings.Target);
                Answer("db", hit, localText, local.Lang);
                return local;
            }

            if (online is not null)
            {
                SttResult? r = null;
                try
                {
                    r = await online;
                    gate.Succeeded();
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    gate.Failed();
                    log.LogWarning("Gemini loi, chuyen offline: {Message}", ex.Message);
                }

                if (r is not null)
                {
                    string text = r.Text.Trim();
                    bool mtFailed = false;
                    string route = "online";
                    if (text.Length > 0 && _mt is not null)
                    {
                        try
                        {
                            var answer = await _mt.TranslateAsync(text, r.Lang, Languages.Destination(r.Lang, settings.Target), ct);
                            _answers[(text, r.Lang)] = answer;
                            route = answer.Route;
                        }
                        catch (Exception ex) when (!ct.IsCancellationRequested)
                        {
                            mtFailed = true;
                            log.LogWarning("Gemini dich loi, dung offline MT: {Message}", ex.Message);
                        }
                    }
                    log.LogInformation("Route {Route}: {Lang} \"{Text}\"", mtFailed ? $"{route}+offline-mt" : route, r.Lang, text);
                    return r;
                }
            }

            if (local is null) throw new InvalidOperationException("offline_stt_unavailable");
            if (learned is not null && books && Lookup(learned, "Tra cau da hoc loi", localText, local.Lang) is { } pair)
            {
                Answer("learned", pair, localText, local.Lang);
                return local;
            }
            log.LogInformation("Route offline-mt: {Lang} \"{Text}\"", local.Lang, localText);
            return local;
        }
        finally
        {
            if (online is not null)
            {
                onlineCts.Cancel();
                Observe(online);
            }
        }
    }

    public async Task<Translation> TranslateAsync(string text, string from, string to, CancellationToken ct)
    {
        if (_answers.TryRemove((text, from), out var cached)) return cached;
        Check(from);
        Check(to);
        return new Translation(await offline.TranslateAsync(text, from, to, ct), "offline-mt");
    }

    void Check(string lang)
    {
        if (_mt is not null) Languages.RequireViEnOffline(lang);
        else Languages.RequireViEn(lang);
    }

    PhraseMatch? Lookup(IPhraseBook book, string error, string text, string lang)
    {
        if (text.Length == 0) return null;
        try
        {
            return book.Find(text, lang);
        }
        catch (Exception ex)
        {
            log.LogWarning("{Error}: {Message}", error, ex.Message);
            return null;
        }
    }

    void Answer(string book, PhraseMatch hit, string text, string lang)
    {
        string route = $"{book}-{(hit.Score >= 1.0 ? "exact" : "fuzzy")}";
        _answers[(text, lang)] = new Translation(hit.Translation, route);
        log.LogInformation("Route {Route}: {Lang} \"{Text}\" -> \"{Translation}\"",
            hit.Score >= 1.0 ? route : $"{route} ({hit.Score.ToString("F2", CultureInfo.InvariantCulture)})", lang, text, hit.Translation);
    }

    void Drain(Task<SttResult> online, ITranslator mt, string target) =>
        _ = online.ContinueWith(async t =>
        {
            if (t.Status != TaskStatus.RanToCompletion)
            {
                _ = t.Exception;
                return;
            }
            string text = t.Result.Text.Trim();
            if (text.Length == 0) return;
            try
            {
                await mt.TranslateAsync(text, t.Result.Lang, Languages.Destination(t.Result.Lang, target), CancellationToken.None);
            }
            catch (Exception ex)
            {
                log.LogDebug("Drain Gemini loi: {Message}", ex.Message);
            }
        }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);

    static void Observe(Task t) => t.ContinueWith(x => _ = x.Exception, TaskContinuationOptions.OnlyOnFaulted);
}

public sealed class HybridTextToSpeech(
    ITextToSpeech? online,
    IOfflineSpeech offline,
    OnlineGate gate,
    IOptions<OfflineOptions> options,
    ILogger<HybridTextToSpeech> log) : ITextToSpeech
{
    readonly OfflineOptions _o = options.Value;

    public async Task<TtsAudio> SynthesizeAsync(string text, string lang, CancellationToken ct)
    {
        if (online is not null && !gate.IsDown)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(_o.GeminiTtsTimeoutSeconds));
            try
            {
                var audio = await online.SynthesizeAsync(text, lang, cts.Token);
                gate.Succeeded();
                return audio;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                gate.Failed();
                log.LogWarning("Gemini TTS loi, dung Piper: {Message}", ex.Message);
            }
        }
        if (online is not null) Languages.RequireViEnOffline(lang);
        else Languages.RequireViEn(lang);
        return new TtsAudio(await offline.SynthesizeAsync(text, lang, ct), Pcm.SampleRate);
    }
}
