using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;
using TranslatorProxy.Audio;
using TranslatorProxy.History;
using TranslatorProxy.Robots;
using TranslatorProxy.Pipeline.Gemini;

namespace TranslatorProxy.Pipeline.OpenRouter;

public sealed class OpenRouterSpeechTranslator(OpenRouterClient client, IOptions<OpenRouterOptions> options, ILogger<OpenRouterSpeechTranslator> log)
    : ISpeechToText, ITranslator, ITextInterpreter
{
    readonly OpenRouterOptions _o = options.Value;
    readonly ConcurrentDictionary<string, string> _translations = new();

    const string Schema = """
        {"type":"object","properties":{
          "lang":{"type":"string"},
          "text":{"type":"string"},
          "translation":{"type":"string"}},
         "required":["lang","text","translation"],"additionalProperties":false}
        """;

    const string TextSchema = """
        {"type":"object","properties":{
          "lang":{"type":"string"},
          "translation":{"type":"string"}},
         "required":["lang","translation"],"additionalProperties":false}
        """;

    public JsonObject BuildTextBody(string text, RobotSettings settings, IReadOnlyList<ContextTurn> history)
    {
        var body = new JsonObject
        {
            ["model"] = _o.Model,
            ["temperature"] = 0,
            ["messages"] = new JsonArray(
                new JsonObject { ["role"] = "system", ["content"] = GeminiSpeechTranslator.TextSystemText(settings, history) },
                new JsonObject { ["role"] = "user", ["content"] = text }),
            ["response_format"] = new JsonObject
            {
                ["type"] = "json_schema",
                ["json_schema"] = new JsonObject { ["name"] = "text_translation", ["strict"] = true, ["schema"] = JsonNode.Parse(TextSchema) },
            },
            ["usage"] = new JsonObject { ["include"] = true },
        };
        if (_o.ReasoningEffort is { Length: > 0 } effort) body["reasoning"] = new JsonObject { ["effort"] = effort };
        if (_o.ProviderSort is { Length: > 0 } sort) body["provider"] = new JsonObject { ["sort"] = sort };
        return body;
    }

    public async Task<TextTranslation> InterpretAsync(string text, RobotSettings settings, IReadOnlyList<ContextTurn> history, CancellationToken ct)
    {
        var reply = await client.ChatAsync(BuildTextBody(text, settings, history), ct);
        var r = GeminiSpeechTranslator.ParseText(reply.Content);
        log.LogInformation("OpenRouter text: {Lang} \"{Text}\" -> \"{Translation}\" (cost ${Cost})", r.Lang, text, r.Translation,
            reply.Cost?.ToString("0.000000", CultureInfo.InvariantCulture) ?? "?");
        return r;
    }

    public JsonObject BuildBody(short[] pcm, RobotSettings settings, IReadOnlyList<ContextTurn> history)
    {
        var body = new JsonObject
        {
            ["model"] = _o.Model,
            ["temperature"] = 0,
            ["messages"] = new JsonArray(
                new JsonObject { ["role"] = "system", ["content"] = GeminiSpeechTranslator.SystemText(settings, history) },
                new JsonObject
                {
                    ["role"] = "user",
                    ["content"] = new JsonArray(new JsonObject
                    {
                        ["type"] = "input_audio",
                        ["input_audio"] = new JsonObject { ["data"] = Convert.ToBase64String(WavFile.ToBytes(pcm)), ["format"] = "wav" },
                    }),
                }),
            ["response_format"] = new JsonObject
            {
                ["type"] = "json_schema",
                ["json_schema"] = new JsonObject { ["name"] = "interpretation", ["strict"] = true, ["schema"] = JsonNode.Parse(Schema) },
            },
            ["usage"] = new JsonObject { ["include"] = true },
        };
        if (_o.ReasoningEffort is { Length: > 0 } effort) body["reasoning"] = new JsonObject { ["effort"] = effort };
        if (_o.ProviderSort is { Length: > 0 } sort) body["provider"] = new JsonObject { ["sort"] = sort };
        return body;
    }

    public async Task<SttResult> TranscribeAsync(short[] pcm, RobotSettings settings, IReadOnlyList<ContextTurn> history, CancellationToken ct)
    {
        var body = BuildBody(pcm, settings, history);
        ChatReply reply;
        try
        {
            reply = await client.ChatAsync(body, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is OperationCanceledException or HttpRequestException)
        {
            log.LogWarning("OpenRouter cham / loi mang ({Type}) -> gui lai 1 lan", ex.GetType().Name);
            reply = await client.ChatAsync(body, ct);
        }
        var r = GeminiSpeechTranslator.ParseResult(reply.Content);
        string srcLang = r.Text.Length == 0 ? "vi" : Languages.Code(r.Lang);
        if (r.Text.Length > 0 && r.Translation.Length > 0) _translations[r.Text] = r.Translation;
        log.LogInformation("OpenRouter STT: {Lang} \"{Text}\" -> \"{Translation}\" (cost ${Cost})", srcLang, r.Text, r.Translation,
            reply.Cost?.ToString("0.000000", CultureInfo.InvariantCulture) ?? "?");
        return new SttResult(r.Text, srcLang, reply.Cost);
    }

    public Task<Translation> TranslateAsync(string text, string from, string to, CancellationToken ct)
    {
        if (_translations.TryRemove(text, out var translated)) return Task.FromResult(new Translation(translated, "openrouter"));
        throw new InvalidOperationException("openrouter_no_translation");
    }
}

public sealed class OpenRouterTextToSpeech(OpenRouterClient client, IOptions<OpenRouterOptions> options, ILogger<OpenRouterTextToSpeech> log)
    : ITextToSpeech
{
    readonly OpenRouterOptions _o = options.Value;

    public async Task<TtsAudio> SynthesizeAsync(string text, string lang, CancellationToken ct)
    {
        string voice = lang == "en" ? _o.VoiceEn : _o.VoiceVi;
        for (int i = 0; ; i++)
        {
            string model = _o.TtsModels[i];
            try
            {
                var (pcm, rate) = await client.SpeechAsync(model, text, voice, ct);
                return new TtsAudio(Dsp.Resample(pcm, rate, Pcm.SampleRate), Pcm.SampleRate, voice);
            }
            catch (OpenRouterHttpException ex) when (ex.Status is 429 or >= 500 && i + 1 < _o.TtsModels.Length && !ct.IsCancellationRequested)
            {
                log.LogWarning("OpenRouter TTS {Model} loi ({Message}) -> thu {Next}", model, ex.Message, _o.TtsModels[i + 1]);
            }
        }
    }
}
