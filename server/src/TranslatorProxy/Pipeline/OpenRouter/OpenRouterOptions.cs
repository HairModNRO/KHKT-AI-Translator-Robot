namespace TranslatorProxy.Pipeline.OpenRouter;

public sealed class OpenRouterOptions
{
    public bool Enabled { get; set; }
    public string ApiKey { get; set; } = "";
    public string KeyFile { get; set; } = "../../secrets/openrouter.txt";
    public string BaseUrl { get; set; } = "https://openrouter.ai/api/v1";
    public string Model { get; set; } = "google/gemini-3.1-flash-lite";
    public string? ReasoningEffort { get; set; } = "minimal";
    public string? ProviderSort { get; set; } = "latency";
    public string[] TtsModels { get; set; } = ["google/gemini-3.8-flash-lite-tts", "google/gemini-3.8-flash-tts"];
    public string VoiceVi { get; set; } = "Kore";
    public string VoiceEn { get; set; } = "Kore";
    public int ChatTimeoutSeconds { get; set; } = 5;
    public int TtsTimeoutSeconds { get; set; } = 12;

    public bool ResolveCredentials(string contentRoot)
    {
        if (ApiKey.Length == 0)
        {
            var path = Path.GetFullPath(Path.Combine(contentRoot, KeyFile));
            if (File.Exists(path))
                ApiKey = File.ReadAllLines(path).Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "";
        }
        return ApiKey.Length > 0;
    }
}
