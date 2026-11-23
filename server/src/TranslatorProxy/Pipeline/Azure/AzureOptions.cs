namespace TranslatorProxy.Pipeline.Azure;

public sealed class AzureOptions
{
    public bool Enabled { get; set; }
    public string Key { get; set; } = "";
    public string Region { get; set; } = "";
    public string KeyFile { get; set; } = "../../secrets/azure.txt";
    public string? SttEndpoint { get; set; }
    public string VoiceVi { get; set; } = "vi-VN-HoaiMyNeural";
    public string VoiceEn { get; set; } = "en-US-JennyNeural";
    public int TimeoutSeconds { get; set; } = 30;

    public bool ResolveCredentials(string contentRoot)
    {
        if (Key.Length == 0 || Region.Length == 0)
        {
            var path = Path.GetFullPath(Path.Combine(contentRoot, KeyFile));
            if (File.Exists(path))
            {
                var lines = File.ReadAllLines(path).Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();
                if (Key.Length == 0 && lines.Length > 0) Key = lines[0];
                if (Region.Length == 0 && lines.Length > 1) Region = lines[1];
            }
        }
        return Key.Length > 0 && Region.Length > 0;
    }

    public static string Locale(string lang) => lang == "en" ? "en-US" : "vi-VN";
}
