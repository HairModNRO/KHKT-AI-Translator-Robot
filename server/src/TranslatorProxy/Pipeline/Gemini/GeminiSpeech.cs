using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;
using TranslatorProxy.Audio;
using TranslatorProxy.History;
using TranslatorProxy.Robots;

namespace TranslatorProxy.Pipeline.Gemini;

public sealed class GeminiSpeechTranslator(GeminiClient client, IOptions<GeminiOptions> options, ILogger<GeminiSpeechTranslator> log)
    : ISpeechToText, ITranslator, ITextInterpreter
{
    readonly GeminiOptions _o = options.Value;
    readonly ConcurrentDictionary<string, string> _translations = new();

    static string Name(string code) => $"{Languages.EnglishName(code)} ({code})";

    public static string TranslationRule(RobotSettings s) => s.Direction switch
    {
        "from-vi" => $"if \"lang\" is vi, into {Name(s.Target)}; otherwise into Vietnamese (vi).",
        "pair" => $"if \"lang\" is {s.PairA}, into {Name(s.PairB)}; if \"lang\" is {s.PairB}, into {Name(s.PairA)}; otherwise into {Name(s.PairA)}.",
        _ => "if \"lang\" is vi, into English (en); otherwise into Vietnamese (vi).",
    };

    public static string Hint(RobotSettings s) => s.Direction switch
    {
        "from-vi" => $" The guest usually speaks {Name(s.Target)}.",
        "pair" => $" The speech is usually in {Name(s.PairA)} or {Name(s.PairB)}.",
        _ => "",
    };

    static string Instruction(RobotSettings settings) =>
        "You are the ears of an interpreter robot between a Vietnamese speaker and a foreign guest. " +
        "1) \"text\": a strict verbatim transcript of ONLY the words actually audible in the audio, in the language " +
        "they were spoken, with punctuation. Never add, guess, complete, continue or invent words or sentences, " +
        "even if the speech sounds cut off or the meaning seems incomplete. Short is fine. Keep slang, swearing " +
        "and filler words as spoken. Skip words you cannot hear clearly instead of guessing them. Never translate " +
        "this field. " +
        "2) \"lang\": the ISO 639-1 code (two lowercase letters, for example vi, en, zh, ja, ko) of the language " +
        "most of the words are in. " +
        $"3) \"translation\": translate exactly \"text\" (nothing more) naturally: {TranslationRule(settings)} " +
        "Do not answer or comment on the content. If there is no intelligible speech, return lang \"none\" and " +
        "empty strings.";

    static readonly string Schema = """
        {"type":"OBJECT","properties":{
          "lang":{"type":"STRING"},
          "text":{"type":"STRING"},
          "translation":{"type":"STRING"}},
         "required":["lang","text","translation"],"propertyOrdering":["lang","text","translation"]}
        """;

    const string ContextRule =
        "\n\nConversation so far (oldest first). Use it ONLY to translate consistently: pronouns and forms of address " +
        "(anh/chị/em/bạn/ông/bà...), names, topic words and register in \"translation\". \"text\" must contain only " +
        "words audible in THIS audio: never copy, continue or complete words from the conversation.\n<conversation>\n";

    const string RepeatRule =
        "</conversation>\nThe audio is a NEW utterance. Transcribe it on its own exactly as heard; if it repeats something " +
        "said earlier, transcribe it again. Never add words that are not audible in this audio.";

    public static string SystemText(RobotSettings settings, IReadOnlyList<ContextTurn> history)
    {
        string head = Instruction(settings) + Hint(settings);
        if (history.Count == 0) return head;
        var sb = new System.Text.StringBuilder(head + ContextRule);
        foreach (var t in history) sb.Append($"[{t.SourceLang}] {OneLine(t.SourceText)} => [{t.TargetLang}] {OneLine(t.TranslatedText)}\n");
        return sb.Append(RepeatRule).ToString();
    }

    static readonly string TextSchema = """
        {"type":"OBJECT","properties":{
          "lang":{"type":"STRING"},
          "translation":{"type":"STRING"}},
         "required":["lang","translation"],"propertyOrdering":["lang","translation"]}
        """;

    const string TextContextRule =
        "\n\nConversation so far (oldest first). Use it ONLY to translate consistently: pronouns and forms of address " +
        "(anh/chị/em/bạn/ông/bà...), names, topic words and register.\n<conversation>\n";

    public static string TextSystemText(RobotSettings settings, IReadOnlyList<ContextTurn> history)
    {
        string head =
            "You are an interpreter robot. The user message is text typed by a person who cannot hear; the robot will " +
            "read your translation aloud. " +
            "1) \"lang\": the ISO 639-1 code (two lowercase letters, for example vi, en, zh, ja, ko) of the language " +
            "most of the text is in. " +
            $"2) \"translation\": translate exactly the text (nothing more) naturally: {TranslationRule(settings)} " +
            "Do not answer or comment on the content." + Hint(settings);
        if (history.Count == 0) return head;
        var sb = new System.Text.StringBuilder(head + TextContextRule);
        foreach (var t in history) sb.Append($"[{t.SourceLang}] {OneLine(t.SourceText)} => [{t.TargetLang}] {OneLine(t.TranslatedText)}\n");
        return sb.Append("</conversation>").ToString();
    }

    public static TextTranslation ParseText(string json)
    {
        using var doc = JsonDocument.Parse(json);
        string Get(string name) => doc.RootElement.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()!.Trim() : "";
        return new(Get("lang").ToLowerInvariant(), Get("translation"));
    }

    JsonObject Generation(string schema)
    {
        var gen = new JsonObject
        {
            ["temperature"] = 0,
            ["responseMimeType"] = "application/json",
            ["responseSchema"] = JsonNode.Parse(schema),
        };
        if (_o.ThinkingLevel is { Length: > 0 } level) gen["thinkingConfig"] = new JsonObject { ["thinkingLevel"] = level };
        else if (_o.ThinkingBudget is int budget) gen["thinkingConfig"] = new JsonObject { ["thinkingBudget"] = budget };
        return gen;
    }

    public async Task<TextTranslation> InterpretAsync(string text, RobotSettings settings, IReadOnlyList<ContextTurn> history, CancellationToken ct)
    {
        var body = new JsonObject
        {
            ["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = TextSystemText(settings, history) }) },
            ["contents"] = new JsonArray(new JsonObject
            {
                ["role"] = "user",
                ["parts"] = new JsonArray(new JsonObject { ["text"] = text }),
            }),
            ["generationConfig"] = Generation(TextSchema),
        };
        var part = await client.GenerateAsync(_o.Model, body, ct);
        var r = ParseText(part["text"]?.GetValue<string>() ?? "");
        log.LogInformation("Gemini text: {Lang} \"{Text}\" -> \"{Translation}\"", r.Lang, text, r.Translation);
        return r;
    }

    static string OneLine(string s) => s.Replace('\r', ' ').Replace('\n', ' ');

    public async Task<SttResult> TranscribeAsync(short[] pcm, RobotSettings settings, IReadOnlyList<ContextTurn> history, CancellationToken ct)
    {
        var body = new JsonObject
        {
            ["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = SystemText(settings, history) }) },
            ["contents"] = new JsonArray(new JsonObject
            {
                ["role"] = "user",
                ["parts"] = new JsonArray(new JsonObject
                {
                    ["inlineData"] = new JsonObject { ["mimeType"] = "audio/wav", ["data"] = Convert.ToBase64String(WavFile.ToBytes(pcm)) },
                }),
            }),
            ["generationConfig"] = Generation(Schema),
        };

        var part = await client.GenerateAsync(_o.Model, body, ct);
        var r = ParseResult(part["text"]?.GetValue<string>() ?? "");
        string srcLang = r.Text.Length == 0 ? "vi" : Languages.Code(r.Lang);
        if (r.Text.Length > 0 && r.Translation.Length > 0) _translations[r.Text] = r.Translation;
        log.LogInformation("Gemini STT: {Lang} \"{Text}\" -> \"{Translation}\"", srcLang, r.Text, r.Translation);
        return new SttResult(r.Text, srcLang);
    }

    public Task<Translation> TranslateAsync(string text, string from, string to, CancellationToken ct)
    {
        if (_translations.TryRemove(text, out var translated)) return Task.FromResult(new Translation(translated, "gemini"));
        throw new InvalidOperationException("gemini_no_translation");
    }

    public sealed record Result(string Lang, string Text, string Translation);

    public static Result ParseResult(string json)
    {
        using var doc = JsonDocument.Parse(json);
        string Get(string name) => doc.RootElement.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()!.Trim() : "";
        var lang = Get("lang").ToLowerInvariant();
        return lang == "none" ? new("none", "", "") : new(lang, Get("text"), Get("translation"));
    }
}

public sealed class GeminiTextToSpeech(GeminiClient client, IOptions<GeminiOptions> options, ILogger<GeminiTextToSpeech> log)
    : ITextToSpeech
{
    readonly GeminiOptions _o = options.Value;

    public async Task<TtsAudio> SynthesizeAsync(string text, string lang, CancellationToken ct)
    {
        string voice = lang == "en" ? _o.VoiceEn : _o.VoiceVi;
        var body = Body(text, lang);
        for (int i = 0; ; i++)
        {
            string model = _o.TtsModels[i];
            try
            {
                return await StreamOnceAsync(model, body, voice, ct);
            }
            catch (GeminiQuotaException) when (i + 1 < _o.TtsModels.Length)
            {
                log.LogWarning("Gemini TTS {Model} het luot (429) -> thu {Next}", model, _o.TtsModels[i + 1]);
            }
        }
    }

    async Task<TtsAudio> StreamOnceAsync(string model, JsonObject body, string voice, CancellationToken ct)
    {
        var raw = new MemoryStream();
        int rate = 0;
        await foreach (var part in client.StreamAsync(model, body, ct))
        {
            var data = part["inlineData"];
            if (data is null) continue;
            var bytes = Convert.FromBase64String(data["data"]!.GetValue<string>());
            if (WavFile.TryParse(bytes, out var wav, out int wavRate))
            {
                raw.Write(Pcm.ToBytes(wav));
                rate = wavRate;
            }
            else
            {
                raw.Write(bytes);
                if (rate == 0) rate = RateFromMime(data["mimeType"]?.GetValue<string>());
            }
        }
        if (raw.Length == 0) throw new InvalidOperationException($"gemini_tts_no_audio {model}");
        var pcm = Pcm.FromBytes(raw.GetBuffer().AsSpan(0, (int)raw.Length & ~1));
        return new TtsAudio(Dsp.Resample(pcm, rate, Pcm.SampleRate), Pcm.SampleRate, voice);
    }

    JsonObject Body(string text, string lang) => new()
    {
        ["contents"] = new JsonArray(new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = text }) }),
        ["generationConfig"] = new JsonObject
        {
            ["responseModalities"] = new JsonArray("AUDIO"),
            ["speechConfig"] = new JsonObject
            {
                ["voiceConfig"] = new JsonObject
                {
                    ["prebuiltVoiceConfig"] = new JsonObject { ["voiceName"] = lang == "en" ? _o.VoiceEn : _o.VoiceVi },
                },
            },
        },
    };

    public static int RateFromMime(string? mime)
    {
        foreach (var p in (mime ?? "").Split(';'))
        {
            var t = p.Trim();
            if (t.StartsWith("rate=") && int.TryParse(t[5..], out int r) && r > 0) return r;
        }
        return 24000;
    }
}
