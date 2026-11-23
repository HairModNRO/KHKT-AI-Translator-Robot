namespace TranslatorProxy.Pipeline.Offline;

public sealed class OfflineOptions
{
    public bool Enabled { get; set; }
    public string BaseUrl { get; set; } = "http://127.0.0.1:8100";
    public string PhraseDb { get; set; } = "C:/models/phrasebook.db";
    public double MatchThreshold { get; set; } = 0.90;
    public double GeminiTimeoutSeconds { get; set; } = 8;
    public double GeminiTtsTimeoutSeconds { get; set; } = 15;
    public double RetryOnlineSeconds { get; set; } = 30;
    public int TimeoutSeconds { get; set; } = 60;
    public double WhisperGraceSeconds { get; set; } = 1.5;
}
