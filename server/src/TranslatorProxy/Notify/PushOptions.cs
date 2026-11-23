namespace TranslatorProxy.Notify;

public sealed class PushOptions
{
    public bool Enabled { get; set; }
    public string CredentialsFile { get; set; } = "../../secrets/firebase.json";
    public int OfflineAlertSeconds { get; set; } = 20;

    public string CredentialsPath(string contentRoot) => Path.GetFullPath(Path.Combine(contentRoot, CredentialsFile));
}
