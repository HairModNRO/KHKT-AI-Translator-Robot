using Google.Protobuf;
using TranslatorProxy.Audio;
using TranslatorProxy.Pipeline.Google;

namespace TranslatorProxy.Tests;

public class GoogleOptionsTests
{
    [Fact]
    public void ResolveCredentials_ReadsKeyFromFile_ConfigWins_MissingFails()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        File.WriteAllLines(Path.Combine(dir, "google.txt"), ["", "  AIza-xyz  "]);
        var o = new GoogleOptions { KeyFile = "google.txt" };
        Assert.True(o.ResolveCredentials(dir));
        Assert.Equal("AIza-xyz", o.ApiKey);

        var c = new GoogleOptions { ApiKey = "k", KeyFile = "khong-co.txt" };
        Assert.True(c.ResolveCredentials(dir));
        Assert.Equal("k", c.ApiKey);

        Assert.False(new GoogleOptions { KeyFile = "khong-co.txt" }.ResolveCredentials(dir));
    }

    [Fact]
    public void StripWavHeader_ReturnsOnlySamples()
    {
        short[] pcm = [1, -2, 300, short.MinValue];
        var path = Path.Combine(Directory.CreateTempSubdirectory().FullName, "a.wav");
        WavFile.Write(path, pcm);
        Assert.Equal(pcm, GoogleTextToSpeech.StripWavHeader(ByteString.CopyFrom(File.ReadAllBytes(path))));
        Assert.Equal(pcm, GoogleTextToSpeech.StripWavHeader(ByteString.CopyFrom(Pcm.ToBytes(pcm))));
    }
}
