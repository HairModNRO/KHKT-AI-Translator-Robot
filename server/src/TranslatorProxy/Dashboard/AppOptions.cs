namespace TranslatorProxy.Dashboard;

public sealed class AppOptions
{
    public string Key { get; set; } = "";
    public string KeyFile { get; set; } = "../../secrets/app.txt";

    public bool ResolveCredentials(string contentRoot)
    {
        Key = Key.Trim();
        if (Key.Length == 0)
        {
            var path = Path.GetFullPath(Path.Combine(contentRoot, KeyFile));
            if (File.Exists(path))
                Key = File.ReadAllLines(path).Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "";
        }
        return Key.Length > 0;
    }
}
