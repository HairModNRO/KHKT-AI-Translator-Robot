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
    public void SystemText_ToVi_EnglishGuest_HintsEnglish()
    {
        string text = GeminiSpeechTranslator.SystemText(new RobotSettings("to-vi", false, 10, "en"), []);
        Assert.Contains("The guest usually speaks English (en).", text);
        Assert.DoesNotContain("guest usually speaks", GeminiSpeechTranslator.SystemText(new RobotSettings("auto", false, 10, "en"), []));
    }

    [Fact]
    public void SystemText_AddsContextBlock_OnlyWhenHistoryExists()
    {
        string plain = GeminiSpeechTranslator.SystemText(RobotSettings.Default, []);
        Assert.DoesNotContain("<conversation>", plain);
        Assert.Equal(plain + " The speech is in Vietnamese (vi).", GeminiSpeechTranslator.SystemText(FromVi, []));

        TranslatorProxy.History.ContextTurn[] history =
        [
            new("vi", "Chị ơi, cái áo này bao nhiêu?", "en", "Excuse me, how much is this shirt?"),
            new("en", "It is 200 thousand.", "vi", "200 nghìn ạ."),
        ];
        string text = GeminiSpeechTranslator.SystemText(FromVi, history);
        Assert.StartsWith(plain, text.Replace(" The speech is in Vietnamese (vi).", ""));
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
    public void SystemText_TranslatesVietnameseIntoTarget_OthersIntoVietnamese()
    {
        string en = GeminiSpeechTranslator.SystemText(RobotSettings.Default, []);
        Assert.Contains("ISO 639-1", en);
        Assert.Contains("if \"lang\" is vi, into English (en); otherwise into Vietnamese (vi)", en);
        string ko = GeminiSpeechTranslator.SystemText(RobotSettings.Default with { Target = "ko" }, []);
        Assert.Contains("if \"lang\" is vi, into Korean (ko); otherwise into Vietnamese (vi)", ko);
        Assert.DoesNotContain("English (en)", ko);
    }

    [Fact]
    public void SystemText_HintsGuestLanguage_OnlyWhenNotEnglish()
    {
        string ko = GeminiSpeechTranslator.SystemText(RobotSettings.Default with { Target = "ko" }, []);
        Assert.Contains("The guest usually speaks Korean (ko).", ko);
        string en = GeminiSpeechTranslator.SystemText(RobotSettings.Default, []);
        Assert.DoesNotContain("The guest usually speaks", en);
    }

    [Fact]
    public void SystemText_ToVi_HintsSpeechIsNotVietnamese()
    {
        string plain = GeminiSpeechTranslator.SystemText(RobotSettings.Default, []);
        Assert.EndsWith("empty strings.", plain);
        Assert.Equal(plain + " The speech is not in Vietnamese. The guest usually speaks English (en).",
            GeminiSpeechTranslator.SystemText(new RobotSettings("to-vi", false, 100), []));
    }
}
