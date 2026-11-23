namespace TranslatorProxy.Pipeline.Gemini;

public sealed class GeminiOptions
{
    public bool Enabled { get; set; }
    public string ApiKey { get; set; } = "";
    public string KeyFile { get; set; } = "../../secrets/gemini.txt";
    public string BaseUrl { get; set; } = "https://generativelanguage.googleapis.com/v1beta";
    public string Model { get; set; } = "gemini-3.1-flash-lite";
    public string? ThinkingLevel { get; set; } = "minimal";
    public int? ThinkingBudget { get; set; }
    public string[] TtsModels { get; set; } =
        ["gemini-3.8-flash-lite-tts", "gemini-3.8-flash-tts", "gemini-2.5-flash-preview-tts", "gemini-3.1-flash-tts-preview"];
    public string VoiceVi { get; set; } = "Kore";
    public string VoiceEn { get; set; } = "Kore";
    public int TimeoutSeconds { get; set; } = 30;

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
