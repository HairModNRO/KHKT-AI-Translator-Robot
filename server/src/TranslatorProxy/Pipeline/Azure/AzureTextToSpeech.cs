using Microsoft.CognitiveServices.Speech;
using Microsoft.Extensions.Options;
using TranslatorProxy.Audio;
using TranslatorProxy.Robots;

namespace TranslatorProxy.Pipeline.Azure;

public sealed class AzureTextToSpeech : ITextToSpeech, IDisposable
{
    readonly AzureOptions _o;
    readonly SpeechSynthesizer _synth;
    readonly SemaphoreSlim _lock = new(1, 1);

    public AzureTextToSpeech(IOptions<AzureOptions> options)
    {
        _o = options.Value;
        var cfg = SpeechConfig.FromSubscription(_o.Key, _o.Region);
        cfg.SetSpeechSynthesisOutputFormat(SpeechSynthesisOutputFormat.Raw16Khz16BitMonoPcm);
        _synth = new SpeechSynthesizer(cfg, null);
    }

    public async Task<TtsAudio> SynthesizeAsync(string text, string lang, CancellationToken ct)
    {
        Languages.RequireViEn(lang);
        string voice = lang == "en" ? _o.VoiceEn : _o.VoiceVi;
        string ssml = $"<speak version='1.0' xml:lang='{AzureOptions.Locale(lang)}'><voice name='{voice}'>" +
                      $"{System.Security.SecurityElement.Escape(text)}</voice></speak>";
        await _lock.WaitAsync(ct);
        try
        {
            using var result = await _synth.SpeakSsmlAsync(ssml).WaitAsync(TimeSpan.FromSeconds(_o.TimeoutSeconds), ct);
            if (result.Reason != ResultReason.SynthesizingAudioCompleted)
            {
                var c = SpeechSynthesisCancellationDetails.FromResult(result);
                throw new InvalidOperationException($"azure_tts {c.ErrorCode}: {c.ErrorDetails}");
            }
            return new TtsAudio(Pcm.FromBytes(result.AudioData), Pcm.SampleRate);
        }
        finally
        {
            _lock.Release();
        }
    }

    public void Dispose()
    {
        _synth.Dispose();
        _lock.Dispose();
    }
}
