using TranslatorProxy.Audio;
using TranslatorProxy.Protocol;

namespace TranslatorProxy.Tests;

public class AdpcmTests
{
    static short[] Tone(int n, double hz, double amp) =>
        Enumerable.Range(0, n).Select(i => (short)(amp * 32767 * Math.Sin(2 * Math.PI * hz * i / 16000))).ToArray();

    [Fact]
    public void Encode_IsFourBitsPerSample()
    {
        Assert.Equal(8000, ImaAdpcm.Encode(new short[16000]).Length);
        Assert.Equal(3, ImaAdpcm.Encode(new short[5]).Length);
    }

    [Theory]
    [InlineData(200, 0.7)]
    [InlineData(1000, 0.3)]
    [InlineData(3000, 0.05)]
    public void RoundTrip_KeepsSignal(double hz, double amp)
    {
        var x = Tone(16000, hz, amp);
        var y = ImaAdpcm.Decode(ImaAdpcm.Encode(x));
        double sig = 0, err = 0;
        for (int i = 800; i < x.Length; i++)
        {
            sig += (double)x[i] * x[i];
            err += (double)(x[i] - y[i]) * (x[i] - y[i]);
        }
        Assert.True(10 * Math.Log10(sig / err) > 15, $"SNR {10 * Math.Log10(sig / err):F1} dB");
    }

    [Fact]
    public void Silence_StaysSilent()
    {
        Assert.All(ImaAdpcm.Decode(ImaAdpcm.Encode(new short[1000])), s => Assert.InRange(s, -8, 8));
    }

    [Fact]
    public void Hello_ParsesCodecAndBuffer()
    {
        Assert.Equal(new ClientMessage("hello", "t5", "ima-adpcm", 98304),
            ClientMessageParser.Parse("""{"type":"hello","fw":"t5","codec":"ima-adpcm","buf":98304}"""));
    }

    [Fact]
    public void TtsStart_WithCodec()
    {
        Assert.Equal("""{"type":"tts_start","rate":16000,"codec":"ima-adpcm"}""", ServerMessages.TtsStart(16000, "ima-adpcm"));
    }
}
