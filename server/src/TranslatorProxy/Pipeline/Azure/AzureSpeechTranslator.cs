using System.Collections.Concurrent;
using Microsoft.CognitiveServices.Speech;
using Microsoft.CognitiveServices.Speech.Audio;
using Microsoft.CognitiveServices.Speech.Translation;
using Microsoft.Extensions.Options;
using TranslatorProxy.Audio;
using TranslatorProxy.Robots;
using TranslatorProxy.History;

namespace TranslatorProxy.Pipeline.Azure;

public sealed class AzureSpeechTranslator(IOptions<AzureOptions> options, ILogger<AzureSpeechTranslator> log)
    : ISpeechToText, ITranslator
{
    readonly AzureOptions _o = options.Value;
    readonly ConcurrentDictionary<string, IReadOnlyDictionary<string, string>> _translations = new();

    public async Task<SttResult> TranscribeAsync(short[] pcm, RobotSettings settings, IReadOnlyList<ContextTurn> history, CancellationToken ct)
    {
        string? lang = settings.ViEnSourceLang;
        var cfg = SpeechTranslationConfig.FromEndpoint(
            new Uri(_o.SttEndpoint ?? $"wss://{_o.Region}.stt.speech.microsoft.com/speech/universal/v2"), _o.Key);
        cfg.SpeechRecognitionLanguage = AzureOptions.Locale(lang ?? "vi");
        cfg.AddTargetLanguage("en");
        cfg.AddTargetLanguage("vi");

        using var push = AudioInputStream.CreatePushStream(AudioStreamFormat.GetWaveFormatPCM(Pcm.SampleRate, 16, 1));
        using var audio = AudioConfig.FromStreamInput(push);
        using var rec = lang is null
            ? new TranslationRecognizer(cfg, AutoDetectSourceLanguageConfig.FromLanguages(["vi-VN", "en-US"]), audio)
            : new TranslationRecognizer(cfg, audio);

        var source = new List<string>();
        var targets = new Dictionary<string, List<string>> { ["en"] = [], ["vi"] = [] };
        string? detected = null, error = null;
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        rec.Recognized += (_, e) =>
        {
            if (e.Result.Reason is not (ResultReason.TranslatedSpeech or ResultReason.RecognizedSpeech)) return;
            if (string.IsNullOrWhiteSpace(e.Result.Text)) return;
            lock (source)
            {
                source.Add(e.Result.Text);
                foreach (var (to, text) in e.Result.Translations)
                    if (targets.TryGetValue(to, out var list)) list.Add(text);
                detected ??= e.Result.Properties.GetProperty(PropertyId.SpeechServiceConnection_AutoDetectSourceLanguageResult);
            }
        };
        rec.Canceled += (_, e) =>
        {
            if (e.Reason == CancellationReason.Error) error = $"{e.ErrorCode}: {e.ErrorDetails}";
            done.TrySetResult();
        };
        rec.SessionStopped += (_, _) => done.TrySetResult();

        await rec.StartContinuousRecognitionAsync();
        push.Write(Pcm.ToBytes(pcm));
        push.Close();
        try
        {
            await done.Task.WaitAsync(TimeSpan.FromSeconds(_o.TimeoutSeconds), ct);
        }
        finally
        {
            await rec.StopContinuousRecognitionAsync();
        }
        if (error is not null) throw new InvalidOperationException($"azure_stt {error}");

        string text = string.Join(' ', source).Trim();
        string srcLang = detected is { Length: > 0 } ? detected[..2].ToLowerInvariant() : lang ?? "vi";
        if (text.Length > 0)
            _translations[text] = targets.ToDictionary(kv => kv.Key, kv => string.Join(' ', kv.Value).Trim());
        log.LogInformation("Azure STT: {Lang} \"{Text}\"", srcLang, text);
        return new SttResult(text, srcLang);
    }

    public Task<Translation> TranslateAsync(string text, string from, string to, CancellationToken ct)
    {
        var found = _translations.TryRemove(text, out var map);
        Languages.RequireViEn(to);
        if (found && map!.TryGetValue(to, out var translated) && translated.Length > 0)
            return Task.FromResult(new Translation(translated, "azure"));
        throw new InvalidOperationException("azure_no_translation");
    }
}
