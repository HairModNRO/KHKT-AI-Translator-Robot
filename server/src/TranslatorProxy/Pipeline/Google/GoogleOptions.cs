namespace TranslatorProxy.Pipeline.Google;

public sealed class GoogleOptions
{
    public bool Enabled { get; set; }
    public string ApiKey { get; set; } = "";
    public string KeyFile { get; set; } = "../../secrets/google.txt";
    public string SttModel { get; set; } = "latest_short";
    public string VoiceVi { get; set; } = "vi-VN-Neural2-A";
    public string VoiceEn { get; set; } = "en-US-Neural2-F";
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

    public static string Locale(string lang) => lang == "en" ? "en-US" : "vi-VN";
}
