using System.Text.Json;
using TranslatorProxy.Audio;
using TranslatorProxy.Protocol;
using TranslatorProxy.Robots;

namespace TranslatorProxy.Tests;

public class PcmTests
{
    [Fact]
    public void RoundTrip_KeepsSamples()
    {
        short[] samples = [0, 1, -1, short.MaxValue, short.MinValue];
        Assert.Equal(samples, Pcm.FromBytes(Pcm.ToBytes(samples)));
    }

    [Fact]
    public void FromBytes_IsLittleEndian_AndDropsOddByte()
    {
        Assert.Equal(new short[] { 0x0201 }, Pcm.FromBytes(new byte[] { 0x01, 0x02, 0xFF }));
    }

    [Fact]
    public void DurationMs_OneSecond() => Assert.Equal(1000, Pcm.DurationMs(16000));
}

public class ProtocolTests
{
    [Fact]
    public void Parse_HelloWithFw()
    {
        Assert.Equal(new ClientMessage("hello", "1.0"), ClientMessageParser.Parse("""{"type":"hello","fw":"1.0"}"""));
    }

    [Fact]
    public void Parse_HelloWithBoot() =>
        Assert.Equal(new ClientMessage("hello", "t5", "ima-adpcm", 98304, "a1b2c3d4"),
            ClientMessageParser.Parse("""{"type":"hello","fw":"t5","codec":"ima-adpcm","buf":98304,"boot":"a1b2c3d4"}"""));

    [Fact]
    public void Parse_StartWithoutFw() =>
        Assert.Equal(new ClientMessage("start", null), ClientMessageParser.Parse("""{"type":"start"}"""));

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"fw":"1.0"}""")]
    [InlineData("""{"type":5}""")]
    [InlineData("[1,2]")]
    public void Parse_Invalid_ReturnsNull(string json) => Assert.Null(ClientMessageParser.Parse(json));

    [Fact]
    public void Config_HasAllFields()
    {
        using var doc = JsonDocument.Parse(ServerMessages.Config(new RobotSettings("en-vi", true, 25)));
        var r = doc.RootElement;
        Assert.Equal("config", r.GetProperty("type").GetString());
        Assert.Equal(25, r.GetProperty("volume").GetInt32());
        Assert.Equal("en-vi", r.GetProperty("dir").GetString());
        Assert.True(r.GetProperty("denoise").GetBoolean());
    }

    [Fact]
    public void State_TtsStart_TtsEnd_Error()
    {
        Assert.Equal("""{"type":"state","state":"idle"}""", ServerMessages.State(RobotStates.Idle));
        Assert.Equal("""{"type":"tts_start","rate":16000}""", ServerMessages.TtsStart(16000));
        Assert.Equal("""{"type":"tts_end"}""", ServerMessages.TtsEnd());
        using var doc = JsonDocument.Parse(ServerMessages.Error("say \"hi\""));
        Assert.Equal("say \"hi\"", doc.RootElement.GetProperty("msg").GetString());
    }
}

public class RobotSettingsTests
{
    [Fact]
    public void Default_IsAuto_NoDenoise_100_English() =>
        Assert.Equal(new RobotSettings("auto", false, 100, "en"), RobotSettings.Default);

    [Theory]
    [InlineData(80, 30)]
    [InlineData(-5, 0)]
    [InlineData(20, 20)]
    public void Clamp_Volume(int volume, int expected) =>
        Assert.Equal(expected, new RobotSettings("vi-en", false, volume).Clamp(30).Volume);

    [Theory]
    [InlineData("fr-de")]
    [InlineData("")]
    [InlineData(null)]
    public void Clamp_UnknownDirection_FallsBackToAuto(string? dir) =>
        Assert.Equal("auto", new RobotSettings(dir!, false, 10).Clamp(30).Direction);

    [Theory]
    [InlineData("vi-en", "from-vi")]
    [InlineData("en-vi", "to-vi")]
    [InlineData("auto", "auto")]
    [InlineData("from-vi", "from-vi")]
    [InlineData("to-vi", "to-vi")]
    public void Clamp_MapsLegacyDirections(string dir, string expected) =>
        Assert.Equal(expected, new RobotSettings(dir, false, 10).Clamp(30).Direction);

    [Theory]
    [InlineData("ko", "ko")]
    [InlineData("pt", "pt")]
    [InlineData("vi", "en")]
    [InlineData("xx", "en")]
    [InlineData(null, "en")]
    public void Clamp_UnknownTarget_FallsBackToEnglish(string? target, string expected) =>
        Assert.Equal(expected, new RobotSettings("auto", false, 10, target!).Clamp(30).Target);

    [Fact]
    public void ForcedSourceLang_ViOnlyForFromVi()
    {
        Assert.Null(new RobotSettings("auto", false, 10).ForcedSourceLang);
        Assert.Equal("vi", new RobotSettings("from-vi", false, 10).ForcedSourceLang);
        Assert.Null(new RobotSettings("to-vi", false, 10).ForcedSourceLang);
    }

    [Theory]
    [InlineData("auto", "en", null)]
    [InlineData("auto", "ko", null)]
    [InlineData("from-vi", "en", "vi")]
    [InlineData("from-vi", "ko", "vi")]
    [InlineData("to-vi", "en", "en")]
    [InlineData("to-vi", "ko", null)]
    public void ViEnSourceLang_HintsOnlyViEnPaths(string dir, string target, string? expected) =>
        Assert.Equal(expected, new RobotSettings(dir, false, 10, target).ViEnSourceLang);

}

public class LanguagesTests
{
    [Fact]
    public void Guests_AreTheFourteenSpecLanguages() =>
        Assert.Equal(new[] { "en", "zh", "ja", "ko", "fr", "de", "es", "ru", "th", "id", "hi", "ar", "it", "pt" }.Order(),
            Languages.Guests.Keys.Order());

    [Theory]
    [InlineData("en", true)]
    [InlineData("ko", true)]
    [InlineData("vi", false)]
    [InlineData("KO", false)]
    [InlineData("xx", false)]
    [InlineData(null, false)]
    public void IsGuest(string? code, bool expected) => Assert.Equal(expected, Languages.IsGuest(code));

    [Theory]
    [InlineData("vi", true)]
    [InlineData("pt", true)]
    [InlineData("xx", false)]
    [InlineData(null, false)]
    public void IsSpeakable(string? code, bool expected) => Assert.Equal(expected, Languages.IsSpeakable(code));

    [Theory]
    [InlineData("vi", "vi")]
    [InlineData("KO", "ko")]
    [InlineData("en-US", "en")]
    [InlineData("zh_TW", "zh")]
    [InlineData("fil", "fil")]
    [InlineData("vie", "vi")]
    [InlineData("", "und")]
    [InlineData("none", "und")]
    [InlineData("Japanese", "und")]
    [InlineData("1a", "und")]
    public void Code_NormalizesOrUnd(string raw, string expected) => Assert.Equal(expected, Languages.Code(raw));

    [Theory]
    [InlineData("vi", "ko", "ko")]
    [InlineData("vi", "en", "en")]
    [InlineData("en", "ko", "vi")]
    [InlineData("ja", "en", "vi")]
    [InlineData("und", "en", "vi")]
    public void Destination_VietnameseGoesToTarget_ElseVietnamese(string source, string target, string expected) =>
        Assert.Equal(expected, Languages.Destination(source, target));

    [Theory]
    [InlineData("vi", "en", true)]
    [InlineData("en", "vi", true)]
    [InlineData("vi", "ko", false)]
    [InlineData("ja", "vi", false)]
    [InlineData("en", "en", false)]
    public void IsViEn_OnlyForVietnameseEnglishPairs(string source, string target, bool expected) =>
        Assert.Equal(expected, Languages.IsViEn(source, target));

    [Fact]
    public void RequireViEn_ThrowsForOtherLanguages()
    {
        Languages.RequireViEn("vi");
        Languages.RequireViEn("en");
        var ex = Assert.Throws<NotSupportedException>(() => Languages.RequireViEn("ko"));
        Assert.Equal("ngôn ngữ ko chưa hỗ trợ ở chế độ này", ex.Message);
    }

    [Fact]
    public void EnglishName_KnownOrCode()
    {
        Assert.Equal("Korean", Languages.EnglishName("ko"));
        Assert.Equal("English", Languages.EnglishName("en"));
        Assert.Equal("xx", Languages.EnglishName("xx"));
    }
}
