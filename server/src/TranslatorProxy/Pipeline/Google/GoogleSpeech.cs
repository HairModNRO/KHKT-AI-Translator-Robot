using Google.Api.Gax.Grpc;
using Google.Cloud.Speech.V1;
using Google.Cloud.TextToSpeech.V1;
using Google.Cloud.Translation.V2;
using Google.Protobuf;
using Microsoft.Extensions.Options;
using TranslatorProxy.Audio;
using TranslatorProxy.History;
using TranslatorProxy.Robots;

namespace TranslatorProxy.Pipeline.Google;

public sealed class GoogleSpeechToText(IOptions<GoogleOptions> options, ILogger<GoogleSpeechToText> log) : ISpeechToText
{
    readonly GoogleOptions _o = options.Value;
    readonly SpeechClient _client = new SpeechClientBuilder { ApiKey = options.Value.ApiKey }.Build();

    public async Task<SttResult> TranscribeAsync(short[] pcm, RobotSettings settings, IReadOnlyList<ContextTurn> history, CancellationToken ct)
    {
        string? lang = settings.ViEnSourceLang;
        var cfg = new RecognitionConfig
        {
            Encoding = RecognitionConfig.Types.AudioEncoding.Linear16,
            SampleRateHertz = Pcm.SampleRate,
            LanguageCode = GoogleOptions.Locale(lang ?? "vi"),
            Model = _o.SttModel,
            EnableAutomaticPunctuation = true,
        };
        if (lang is null) cfg.AlternativeLanguageCodes.Add("en-US");

        var resp = await _client.RecognizeAsync(cfg, RecognitionAudio.FromBytes(Pcm.ToBytes(pcm)),
            CallSettings.FromCancellationToken(ct).WithTimeout(TimeSpan.FromSeconds(_o.TimeoutSeconds)));

        string text = string.Join(' ', resp.Results.Select(r => r.Alternatives.FirstOrDefault()?.Transcript?.Trim())
            .Where(t => !string.IsNullOrEmpty(t))).Trim();
        string? code = resp.Results.Select(r => r.LanguageCode).FirstOrDefault(c => !string.IsNullOrEmpty(c));
        string srcLang = code is { Length: >= 2 } ? code[..2].ToLowerInvariant() : lang ?? "vi";
        log.LogInformation("Google STT: {Lang} \"{Text}\"", srcLang, text);
        return new SttResult(text, srcLang);
    }
}

public sealed class GoogleTranslator(IOptions<GoogleOptions> options) : ITranslator
{
    readonly TranslationClient _client = TranslationClient.CreateFromApiKey(options.Value.ApiKey);

    public async Task<Translation> TranslateAsync(string text, string from, string to, CancellationToken ct)
    {
        Languages.RequireViEn(to);
        var r = await _client.TranslateTextAsync(text, to, from, cancellationToken: ct);
        return new Translation(r.TranslatedText, "google");
    }
}

public sealed class GoogleTextToSpeech(IOptions<GoogleOptions> options) : ITextToSpeech
{
    readonly GoogleOptions _o = options.Value;
    readonly TextToSpeechClient _client = new TextToSpeechClientBuilder { ApiKey = options.Value.ApiKey }.Build();

    public async Task<TtsAudio> SynthesizeAsync(string text, string lang, CancellationToken ct)
    {
        Languages.RequireViEn(lang);
        var resp = await _client.SynthesizeSpeechAsync(new SynthesizeSpeechRequest
        {
            Input = new SynthesisInput { Text = text },
            Voice = new VoiceSelectionParams { LanguageCode = GoogleOptions.Locale(lang), Name = lang == "en" ? _o.VoiceEn : _o.VoiceVi },
            AudioConfig = new AudioConfig { AudioEncoding = AudioEncoding.Linear16, SampleRateHertz = Pcm.SampleRate },
        }, CallSettings.FromCancellationToken(ct).WithTimeout(TimeSpan.FromSeconds(_o.TimeoutSeconds)));
        return new TtsAudio(StripWavHeader(resp.AudioContent), Pcm.SampleRate);
    }

    public static short[] StripWavHeader(ByteString audio)
    {
        var b = audio.ToByteArray();
        return WavFile.TryParse(b, out var pcm, out _) ? pcm : Pcm.FromBytes(b);
    }
}
