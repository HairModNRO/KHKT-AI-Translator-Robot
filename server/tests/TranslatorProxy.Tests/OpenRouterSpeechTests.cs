using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TranslatorProxy.Audio;
using TranslatorProxy.History;
using TranslatorProxy.Pipeline;
using TranslatorProxy.Pipeline.Gemini;
using TranslatorProxy.Pipeline.OpenRouter;
using TranslatorProxy.Robots;

namespace TranslatorProxy.Tests;

public class OpenRouterSpeechTests
{
    sealed class HangOnceHandler(string content) : HttpMessageHandler
    {
        public int Calls;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (Interlocked.Increment(ref Calls) == 1) await Task.Delay(Timeout.Infinite, ct);
            var body = new System.Text.Json.Nodes.JsonObject
            {
                ["choices"] = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject
                {
                    ["message"] = new System.Text.Json.Nodes.JsonObject { ["content"] = content },
                }),
            };
            return OpenRouterTests.Json(body.ToJsonString());
        }
    }

    [Fact]
    public async Task Transcribe_RetriesOnceAfterOwnTimeout()
    {
        var h = new HangOnceHandler("""{"lang":"vi","text":"Xin chào","translation":"Hello"}""");
        var opt = OpenRouterTests.Opt();
        opt.ChatTimeoutSeconds = 1;
        var o = Options.Create(opt);
        var stt = new OpenRouterSpeechTranslator(new OpenRouterClient(new HttpClient(h), o), o, NullLogger<OpenRouterSpeechTranslator>.Instance);
        var r = await stt.TranscribeAsync(new short[1600], RobotSettings.Default, [], default);
        Assert.Equal(new SttResult("Xin chào", "vi"), r);
        Assert.Equal(2, h.Calls);
    }

    static (OpenRouterSpeechTranslator, OpenRouterTests.Handler) Stt(string content)
    {
        var h = new OpenRouterTests.Handler((_, _) => OpenRouterTests.Json(
            new System.Text.Json.Nodes.JsonObject
            {
                ["choices"] = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject
                {
                    ["message"] = new System.Text.Json.Nodes.JsonObject { ["content"] = content },
                }),
                ["usage"] = new System.Text.Json.Nodes.JsonObject { ["cost"] = 0.00015 },
            }.ToJsonString()));
        var o = Options.Create(OpenRouterTests.Opt());
        return (new OpenRouterSpeechTranslator(new OpenRouterClient(new HttpClient(h), o), o, NullLogger<OpenRouterSpeechTranslator>.Instance), h);
    }

    [Fact]
    public void BuildBody_HasAudioPromptSchemaAndSpeedOptions()
    {
        var (stt, _) = Stt("{}");
        ContextTurn[] history = [new("vi", "Chị ơi", "en", "Excuse me")];
        var settings = new RobotSettings("from-vi", false, 100, "ko");
        var pcm = new short[1600];
        var body = stt.BuildBody(pcm, settings, history);
        Assert.Equal("google/gemini-3.1-flash-lite", body["model"]!.GetValue<string>());
        Assert.Equal(0, body["temperature"]!.GetValue<int>());
        var messages = body["messages"]!.AsArray();
        Assert.Equal("system", messages[0]!["role"]!.GetValue<string>());
        string system = messages[0]!["content"]!.GetValue<string>();
        Assert.Equal(GeminiSpeechTranslator.SystemText(settings, history), system);
        Assert.Contains("Korean (ko)", system);
        var part = messages[1]!["content"]![0]!;
        Assert.Equal("input_audio", part["type"]!.GetValue<string>());
        Assert.Equal("wav", part["input_audio"]!["format"]!.GetValue<string>());
        Assert.Equal(Convert.ToBase64String(WavFile.ToBytes(pcm)), part["input_audio"]!["data"]!.GetValue<string>());
        var format = body["response_format"]!;
        Assert.Equal("json_schema", format["type"]!.GetValue<string>());
        Assert.True(format["json_schema"]!["strict"]!.GetValue<bool>());
        Assert.Equal(new[] { "lang", "text", "translation" }, format["json_schema"]!["schema"]!["required"]!.AsArray().Select(n => n!.GetValue<string>()));
        var lang = format["json_schema"]!["schema"]!["properties"]!["lang"]!;
        Assert.Equal("string", lang["type"]!.GetValue<string>());
        Assert.Null(lang["enum"]);
        Assert.Equal("minimal", body["reasoning"]!["effort"]!.GetValue<string>());
        Assert.Equal("latency", body["provider"]!["sort"]!.GetValue<string>());
        Assert.True(body["usage"]!["include"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Transcribe_ParsesJson_TranslateReturnsOpenRouterRoute()
    {
        var (stt, h) = Stt("""{"lang":"vi","text":"Xin chào","translation":"Hello"}""");
        var r = await stt.TranscribeAsync(new short[1600], RobotSettings.Default, [], default);
        Assert.Equal(new SttResult("Xin chào", "vi", 0.00015), r);
        Assert.Equal(new Translation("Hello", "openrouter"), await stt.TranslateAsync("Xin chào", "vi", "en", default));
        Assert.Single(h.Seen);
        await Assert.ThrowsAsync<InvalidOperationException>(() => stt.TranslateAsync("Xin chào", "vi", "en", default));
    }

    [Fact]
    public async Task Transcribe_NoneLang_ReturnsEmptyText()
    {
        var (stt, _) = Stt("""{"lang":"none","text":"","translation":""}""");
        var r = await stt.TranscribeAsync(new short[1600], new RobotSettings("from-vi", false, 100, "ko"), [], default);
        Assert.Equal(new SttResult("", "vi", 0.00015), r);
    }

    [Fact]
    public async Task Transcribe_ForeignLang_KeepsCode()
    {
        var (stt, _) = Stt("""{"lang":"ja","text":"こんにちは","translation":"Xin chào"}""");
        var r = await stt.TranscribeAsync(new short[1600], RobotSettings.Default, [], default);
        Assert.Equal(new SttResult("こんにちは", "ja", 0.00015), r);
        Assert.Equal(new Translation("Xin chào", "openrouter"), await stt.TranslateAsync("こんにちは", "ja", "vi", default));
    }

    [Fact]
    public async Task Transcribe_InvalidLang_BecomesUnd()
    {
        var (stt, _) = Stt("""{"lang":"Japanese","text":"こんにちは","translation":"Xin chào"}""");
        var r = await stt.TranscribeAsync(new short[1600], RobotSettings.Default, [], default);
        Assert.Equal("und", r.Lang);
    }

    [Fact]
    public async Task Tts_ResamplesTo16k_TagsVoice()
    {
        var pcm = new short[24000];
        for (int i = 0; i < pcm.Length; i++) pcm[i] = (short)(8000 * Math.Sin(2 * Math.PI * 440 * i / 24000.0));
        var h = new OpenRouterTests.Handler((_, _) => OpenRouterTests.PcmResponse(pcm));
        var o = Options.Create(OpenRouterTests.Opt());
        var tts = new OpenRouterTextToSpeech(new OpenRouterClient(new HttpClient(h), o), o, NullLogger<OpenRouterTextToSpeech>.Instance);
        var a = await tts.SynthesizeAsync("Hello", "en", default);
        Assert.Equal((Pcm.SampleRate, "Kore"), (a.SampleRate, a.Voice));
        Assert.InRange(a.Pcm.Length, 15900, 16100);
        Assert.Equal("google/gemini-3.8-flash-lite-tts", h.Seen[0].Body!["model"]!.GetValue<string>());
    }

    [Fact]
    public async Task Tts_NextModelOnError_ThrowsWhenAllFail()
    {
        int n = 0;
        var h = new OpenRouterTests.Handler((_, _) => n++ == 0
            ? OpenRouterTests.Json("""{"error":{"message":"busy"}}""", HttpStatusCode.TooManyRequests)
            : OpenRouterTests.PcmResponse(new short[2400]));
        var o = Options.Create(OpenRouterTests.Opt());
        var tts = new OpenRouterTextToSpeech(new OpenRouterClient(new HttpClient(h), o), o, NullLogger<OpenRouterTextToSpeech>.Instance);
        await tts.SynthesizeAsync("Hi", "vi", default);
        Assert.Equal(new[] { "google/gemini-3.8-flash-lite-tts", "google/gemini-3.8-flash-tts" },
            h.Seen.Select(s => s.Body!["model"]!.GetValue<string>()));

        var down = new OpenRouterTests.Handler((_, _) => OpenRouterTests.Json("""{"error":{"message":"down"}}""", HttpStatusCode.BadGateway));
        var tts2 = new OpenRouterTextToSpeech(new OpenRouterClient(new HttpClient(down), o), o, NullLogger<OpenRouterTextToSpeech>.Instance);
        await Assert.ThrowsAsync<OpenRouterHttpException>(() => tts2.SynthesizeAsync("Hi", "vi", default));
        Assert.Equal(2, down.Seen.Count);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, 2)]
    [InlineData(HttpStatusCode.ServiceUnavailable, 2)]
    [InlineData(HttpStatusCode.PaymentRequired, 1)]
    [InlineData(HttpStatusCode.BadRequest, 1)]
    public async Task Tts_NextModelOnlyOn429And5xx(HttpStatusCode code, int calls)
    {
        var h = new OpenRouterTests.Handler((_, _) => OpenRouterTests.Json("""{"error":{"message":"x"}}""", code));
        var o = Options.Create(OpenRouterTests.Opt());
        var tts = new OpenRouterTextToSpeech(new OpenRouterClient(new HttpClient(h), o), o, NullLogger<OpenRouterTextToSpeech>.Instance);
        var e = await Assert.ThrowsAsync<OpenRouterHttpException>(() => tts.SynthesizeAsync("Hi", "vi", default));
        Assert.Equal((int)code, e.Status);
        Assert.Equal(calls, h.Seen.Count);
    }

    [Fact]
    public async Task Tts_NotAudio_NoSecondModel()
    {
        var h = new OpenRouterTests.Handler((_, _) => OpenRouterTests.Json("""{"ok":true}"""));
        var o = Options.Create(OpenRouterTests.Opt());
        var tts = new OpenRouterTextToSpeech(new OpenRouterClient(new HttpClient(h), o), o, NullLogger<OpenRouterTextToSpeech>.Instance);
        await Assert.ThrowsAsync<InvalidOperationException>(() => tts.SynthesizeAsync("Hi", "vi", default));
        Assert.Single(h.Seen);
    }

    [Fact]
    public async Task Tts_OwnTimeout_NoSecondModel()
    {
        var slow = new OpenRouterTests.SlowHandler();
        var opt = OpenRouterTests.Opt();
        opt.TtsTimeoutSeconds = 1;
        var o = Options.Create(opt);
        var tts = new OpenRouterTextToSpeech(new OpenRouterClient(new HttpClient(slow), o), o, NullLogger<OpenRouterTextToSpeech>.Instance);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => tts.SynthesizeAsync("Hi", "vi", default));
        Assert.Equal(1, slow.Calls);
    }

    [Fact]
    public async Task Interpret_SendsTypedTextWithTextPrompt_ParsesReply()
    {
        var (stt, h) = Stt("""{"lang":"vi","translation":"[ko] Xin chào"}""");
        var settings = new RobotSettings("from-vi", false, 100, "ko");
        var r = await stt.InterpretAsync("Xin chào", settings, [], default);
        Assert.Equal(new TextTranslation("vi", "[ko] Xin chào"), r);
        var body = stt.BuildTextBody("Xin chào", settings, []);
        Assert.Equal(GeminiSpeechTranslator.TextSystemText(settings, []), body["messages"]![0]!["content"]!.GetValue<string>());
        Assert.Equal("Xin chào", body["messages"]![1]!["content"]!.GetValue<string>());
        Assert.Equal("json_schema", body["response_format"]!["type"]!.GetValue<string>());
        Assert.Single(h.Seen);
    }
}
