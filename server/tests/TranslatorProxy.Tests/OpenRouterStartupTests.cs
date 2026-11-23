using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using TranslatorProxy.Pipeline;
using TranslatorProxy.Pipeline.OpenRouter;

namespace TranslatorProxy.Tests;

public class OpenRouterStartupTests
{
    static WebApplicationFactory<Program> App(params (string Key, string Value)[] settings) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            foreach (var (k, v) in settings) b.UseSetting(k, v);
        });

    [Fact]
    public async Task OpenRouterAndGemini_ResolveFallbackPair()
    {
        await using var f = App(("OpenRouter:Enabled", "true"), ("OpenRouter:ApiKey", "or-key"), ("Gemini:Enabled", "true"), ("Gemini:ApiKey", "g-key"));
        Assert.IsType<FallbackSpeechTranslator>(f.Services.GetRequiredService<ISpeechToText>());
        Assert.IsType<FallbackSpeechTranslator>(f.Services.GetRequiredService<ITranslator>());
        Assert.IsType<FallbackTextToSpeech>(f.Services.GetRequiredService<ITextToSpeech>());
    }

    [Fact]
    public async Task OpenRouterAlone_ResolvesOpenRouter()
    {
        await using var f = App(("OpenRouter:Enabled", "true"), ("OpenRouter:ApiKey", "or-key"));
        Assert.IsType<OpenRouterSpeechTranslator>(f.Services.GetRequiredService<ISpeechToText>());
        Assert.IsType<OpenRouterSpeechTranslator>(f.Services.GetRequiredService<ITranslator>());
        Assert.IsType<OpenRouterTextToSpeech>(f.Services.GetRequiredService<ITextToSpeech>());
    }

    [Fact]
    public void OpenRouterWithoutKey_FailsStartup()
    {
        using var f = App(("OpenRouter:Enabled", "true"), ("OpenRouter:KeyFile", "khong-co-file.txt"));
        var ex = Assert.ThrowsAny<Exception>(() => f.Services);
        Assert.Contains("khong-co-file.txt", ex.ToString());
    }

    [Fact]
    public void OpenRouterWithAzure_FailsStartup()
    {
        using var f = App(("OpenRouter:Enabled", "true"), ("OpenRouter:ApiKey", "or-key"), ("Azure:Enabled", "true"));
        var ex = Assert.ThrowsAny<Exception>(() => f.Services);
        Assert.Contains("Chi bat 1", ex.ToString());
    }
}
