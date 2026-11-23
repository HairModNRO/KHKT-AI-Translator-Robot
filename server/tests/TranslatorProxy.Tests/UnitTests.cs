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
    public void Default_IsAuto_NoDenoise_70() =>
        Assert.Equal(new RobotSettings("auto", false, 100), RobotSettings.Default);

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

    [Fact]
    public void ForcedSourceLang_NullForAuto_ElseFirstPart()
    {
        Assert.Null(new RobotSettings("auto", false, 10).ForcedSourceLang);
        Assert.Equal("en", new RobotSettings("en-vi", false, 10).ForcedSourceLang);
    }

    [Fact]
    public void OtherLang_Swaps()
    {
        Assert.Equal("en", RobotSettings.OtherLang("vi"));
        Assert.Equal("vi", RobotSettings.OtherLang("en"));
    }
}
