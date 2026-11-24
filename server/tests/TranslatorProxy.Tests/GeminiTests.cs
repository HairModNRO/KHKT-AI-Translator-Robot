using TranslatorProxy.Audio;
using TranslatorProxy.Pipeline.Gemini;
using TranslatorProxy.Robots;

namespace TranslatorProxy.Tests;

public class GeminiTests
{
    static readonly RobotSettings FromVi = new("from-vi", false, 100);

    [Fact]
    public void ResolveCredentials_ReadsKeyFromFile_MissingFails()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        File.WriteAllLines(Path.Combine(dir, "gemini.txt"), ["", "  AIza-abc  "]);
        var o = new GeminiOptions { KeyFile = "gemini.txt" };
        Assert.True(o.ResolveCredentials(dir));
        Assert.Equal("AIza-abc", o.ApiKey);
        Assert.False(new GeminiOptions { KeyFile = "khong-co.txt" }.ResolveCredentials(dir));
    }

    [Fact]
    public void ParseResult_ReadsFields_AndNoneClearsText()
    {
        var r = GeminiSpeechTranslator.ParseResult("""{"lang":"VI","text":" Xin chào ","translation":"Hello"}""");
        Assert.Equal(new GeminiSpeechTranslator.Result("vi", "Xin chào", "Hello"), r);
        Assert.Equal(new GeminiSpeechTranslator.Result("none", "", ""),
            GeminiSpeechTranslator.ParseResult("""{"lang":"none","text":"uh","translation":"uh"}"""));
    }

    [Fact]
    public void FirstPart_ExtractsPart_OrThrowsWithReason()
    {
        var part = GeminiClient.FirstPart("""{"candidates":[{"content":{"parts":[{"text":"hi"}]}}]}""");
        Assert.Equal("hi", part["text"]!.GetValue<string>());
        var ex = Assert.Throws<InvalidOperationException>(() =>
            GeminiClient.FirstPart("""{"candidates":[{"finishReason":"SAFETY"}]}"""));
        Assert.Contains("SAFETY", ex.Message);
    }

    [Theory]
    [InlineData("audio/L16;codec=pcm;rate=24000", 24000)]
    [InlineData("audio/L16; rate=22050", 22050)]
    [InlineData(null, 24000)]
    public void RateFromMime_Parses(string? mime, int rate) => Assert.Equal(rate, GeminiTextToSpeech.RateFromMime(mime));

    [Fact]
    public void WavTryParse_ReadsRateAndSamples_RejectsRawPcm()
    {
        short[] pcm = [5, -6, 7000];
        Assert.True(WavFile.TryParse(WavFile.ToBytes(pcm, 24000), out var got, out int rate));
        Assert.Equal(pcm, got);
        Assert.Equal(24000, rate);
        Assert.False(WavFile.TryParse(Pcm.ToBytes(pcm), out _, out _));
    }

    [Fact]
    public void Resample_24kTo16k_KeepsToneAndLength()
    {
        const int n = 24000;
        var x = new short[n];
        for (int i = 0; i < n; i++) x[i] = (short)(16000 * Math.Sin(2 * Math.PI * 1000 * i / 24000.0));

        var y = Dsp.Resample(x, 24000, 16000);

        Assert.Equal(16000, y.Length);
        double err = 0, peak = 0;
        for (int i = 1000; i < 15000; i++)
        {
            double expect = 16000 * Math.Sin(2 * Math.PI * 1000 * i / 16000.0);
            err = Math.Max(err, Math.Abs(y[i] - expect));
            peak = Math.Max(peak, Math.Abs(y[i]));
        }
        Assert.InRange(peak, 15500, 16500);
        Assert.True(err < 500, $"sai so {err}");
    }

    [Fact]
    public void Resample_RemovesToneAboveNewNyquist()
    {
        var x = new short[24000];
        for (int i = 0; i < x.Length; i++) x[i] = (short)(16000 * Math.Sin(2 * Math.PI * 10000 * i / 24000.0));
        var y = Dsp.Resample(x, 24000, 16000);
        double peak = 0;
        for (int i = 1000; i < 15000; i++) peak = Math.Max(peak, Math.Abs(y[i]));
        Assert.True(peak < 800, $"con lai {peak}");
    }

    [Fact]
    public void SystemText_AddsContextBlock_OnlyWhenHistoryExists()
    {
        string plain = GeminiSpeechTranslator.SystemText(RobotSettings.Default, []);
        Assert.DoesNotContain("<conversation>", plain);
        Assert.Equal(plain + " The guest usually speaks English (en).", GeminiSpeechTranslator.SystemText(FromVi, []));

        TranslatorProxy.History.ContextTurn[] history =
        [
            new("vi", "Chị ơi, cái áo này bao nhiêu?", "en", "Excuse me, how much is this shirt?"),
            new("en", "It is 200 thousand.", "vi", "200 nghìn ạ."),
        ];
        string text = GeminiSpeechTranslator.SystemText(FromVi, history);
        Assert.StartsWith(plain, text.Replace(" The guest usually speaks English (en).", ""));
        Assert.Contains("never copy", text);
        int open = text.IndexOf("\n<conversation>\n", StringComparison.Ordinal);
        int first = text.IndexOf("[vi] Chị ơi, cái áo này bao nhiêu? => [en] Excuse me, how much is this shirt?\n", StringComparison.Ordinal);
        int second = text.IndexOf("[en] It is 200 thousand. => [vi] 200 nghìn ạ.\n", StringComparison.Ordinal);
        int close = text.IndexOf("</conversation>\n", StringComparison.Ordinal);
        int rule = text.IndexOf("The audio is a NEW utterance.", StringComparison.Ordinal);
        Assert.True(open > 0 && first > open && second > first && close > second && rule > close);
        Assert.Contains("if it repeats something said earlier, transcribe it again", text[rule..]);
        Assert.Contains("Never add words that are not audible in this audio.", text[rule..]);
    }

    [Fact]
    public void SystemText_PutsEachTurnOnOneLine()
    {
        TranslatorProxy.History.ContextTurn[] history = [new("vi", "Dòng một\nDòng hai", "en", "Line one\r\nLine two")];
        string text = GeminiSpeechTranslator.SystemText(RobotSettings.Default, history);
        int open = text.IndexOf("<conversation>\n", StringComparison.Ordinal) + "<conversation>\n".Length;
        int close = text.IndexOf("</conversation>", StringComparison.Ordinal);
        Assert.Equal("[vi] Dòng một Dòng hai => [en] Line one  Line two\n", text[open..close]);
    }

    [Fact]
    public void SystemText_Auto_VietnameseToEnglish_IgnoresTarget()
    {
        string text = GeminiSpeechTranslator.SystemText(RobotSettings.Default with { Target = "ko" }, []);
        Assert.Contains("ISO 639-1", text);
        Assert.Contains("if \"lang\" is vi, into English (en); otherwise into Vietnamese (vi).", text);
        Assert.DoesNotContain("Korean", text);
        Assert.DoesNotContain("usually", text);
    }

    [Fact]
    public void SystemText_FromVi_VietnameseToTarget_HintsGuest()
    {
        string text = GeminiSpeechTranslator.SystemText(new RobotSettings("from-vi", false, 100, "ko"), []);
        Assert.Contains("if \"lang\" is vi, into Korean (ko); otherwise into Vietnamese (vi).", text);
        Assert.EndsWith(" The guest usually speaks Korean (ko).", text);
    }

    [Fact]
    public void SystemText_Pair_TranslatesBothWays_ThirdIntoFirst()
    {
        string text = GeminiSpeechTranslator.SystemText(new RobotSettings("pair", false, 100, "en", "ko", "ja"), []);
        Assert.Contains("if \"lang\" is ko, into Japanese (ja); if \"lang\" is ja, into Korean (ko); otherwise into Korean (ko).", text);
        Assert.EndsWith(" The speech is usually in Korean (ko) or Japanese (ja).", text);
    }

    [Fact]
    public void SystemText_Pair_NamesVietnamese()
    {
        string text = GeminiSpeechTranslator.SystemText(new RobotSettings("pair", false, 100, "en", "vi", "zh"), []);
        Assert.Contains("if \"lang\" is vi, into Chinese (zh); if \"lang\" is zh, into Vietnamese (vi); otherwise into Vietnamese (vi).", text);
    }

    [Fact]
    public void TextSystemText_UsesModeRule_AndContext()
    {
        var pair = new RobotSettings("pair", false, 100, "en", "ko", "ja");
        string plain = GeminiSpeechTranslator.TextSystemText(pair, []);
        Assert.Contains("typed", plain);
        Assert.Contains(GeminiSpeechTranslator.TranslationRule(pair), plain);
        Assert.EndsWith(GeminiSpeechTranslator.Hint(pair), plain);
        Assert.DoesNotContain("<conversation>", plain);
        string text = GeminiSpeechTranslator.TextSystemText(pair, [new("ko", "안녕", "ja", "こんにちは")]);
        Assert.Contains("<conversation>\n[ko] 안녕 => [ja] こんにちは\n</conversation>", text);
    }

    [Fact]
    public void ParseText_ReadsLangAndTranslation()
    {
        Assert.Equal(new TranslatorProxy.Pipeline.TextTranslation("vi", "Hello"),
            GeminiSpeechTranslator.ParseText("""{"lang":" VI ","translation":" Hello "}"""));
    }
}
