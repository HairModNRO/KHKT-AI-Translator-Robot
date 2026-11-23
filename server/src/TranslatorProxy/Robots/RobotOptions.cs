namespace TranslatorProxy.Robots;

public sealed class RobotOptions
{
    public const string DefaultRobotId = "robot-01";

    public Dictionary<string, string> Keys { get; set; } = new();
    public string KeyFile { get; set; } = "../../secrets/robot-key.txt";
    public int MaxVolume { get; set; } = 100;
    public int MaxUtteranceSeconds { get; set; } = 30;

    public string KeyFilePath(string contentRoot) => Path.GetFullPath(Path.Combine(contentRoot, KeyFile));

    public bool ResolveCredentials(string contentRoot)
    {
        var path = KeyFilePath(contentRoot);
        if (!File.Exists(path)) return false;
        var key = File.ReadAllLines(path).Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0);
        if (key is null) return false;
        Keys[DefaultRobotId] = key;
        return true;
    }

    public static void RequireFileKey(bool isService, bool loaded, string path)
    {
        if (isService && !loaded)
            throw new InvalidOperationException($"Robot key file missing or empty: {path}");
    }
}
