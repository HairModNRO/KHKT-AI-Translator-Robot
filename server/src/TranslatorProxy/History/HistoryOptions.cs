namespace TranslatorProxy.History;

public sealed class HistoryOptions
{
    public bool Enabled { get; set; }
    public string Db { get; set; } = "C:/models/history.db";
    public int ContextTurns { get; set; } = 20;
}
