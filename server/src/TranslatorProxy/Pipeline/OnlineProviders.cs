using TranslatorProxy.Pipeline.Gemini;
using TranslatorProxy.Pipeline.OpenRouter;

namespace TranslatorProxy.Pipeline;

public sealed record OnlineProviders(ISpeechToText Stt, ITranslator Mt, ITextToSpeech Tts)
{
    public static OnlineProviders Create(IServiceProvider sp, bool gemini, bool openRouter)
    {
        if (openRouter && gemini)
        {
            var or = sp.GetRequiredService<OpenRouterSpeechTranslator>();
            var g = sp.GetRequiredService<GeminiSpeechTranslator>();
            var stt = new FallbackSpeechTranslator(or, or, g, g, sp.GetRequiredService<ILogger<FallbackSpeechTranslator>>());
            var tts = new FallbackTextToSpeech(sp.GetRequiredService<OpenRouterTextToSpeech>(), sp.GetRequiredService<GeminiTextToSpeech>(),
                sp.GetRequiredService<ILogger<FallbackTextToSpeech>>());
            return new(stt, stt, tts);
        }
        if (openRouter)
        {
            var or = sp.GetRequiredService<OpenRouterSpeechTranslator>();
            return new(or, or, sp.GetRequiredService<OpenRouterTextToSpeech>());
        }
        var gm = sp.GetRequiredService<GeminiSpeechTranslator>();
        return new(gm, gm, sp.GetRequiredService<GeminiTextToSpeech>());
    }
}
