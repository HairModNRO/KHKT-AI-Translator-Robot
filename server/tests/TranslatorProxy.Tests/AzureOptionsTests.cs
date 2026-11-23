using TranslatorProxy.Pipeline.Azure;

namespace TranslatorProxy.Tests;

public class AzureOptionsTests
{
    [Fact]
    public void ResolveCredentials_ReadsKeyAndRegionFromFile()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        File.WriteAllLines(Path.Combine(dir, "azure.txt"), ["  abc123  ", "", "southeastasia"]);
        var o = new AzureOptions { KeyFile = "azure.txt" };

        Assert.True(o.ResolveCredentials(dir));
        Assert.Equal(("abc123", "southeastasia"), (o.Key, o.Region));
    }

    [Fact]
    public void ResolveCredentials_ConfigWinsOverFile_AndMissingFileFails()
    {
        var o = new AzureOptions { Key = "k", Region = "r", KeyFile = "khong-co.txt" };
        Assert.True(o.ResolveCredentials(Path.GetTempPath()));
        Assert.Equal(("k", "r"), (o.Key, o.Region));

        Assert.False(new AzureOptions { KeyFile = "khong-co.txt" }.ResolveCredentials(Path.GetTempPath()));
    }

    [Theory]
    [InlineData("en", "en-US")]
    [InlineData("vi", "vi-VN")]
    public void Locale_MapsLang(string lang, string locale) => Assert.Equal(locale, AzureOptions.Locale(lang));
}
