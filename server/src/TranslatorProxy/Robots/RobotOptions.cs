namespace TranslatorProxy.Robots;

public sealed class RobotOptions
{
    public Dictionary<string, string> Keys { get; set; } = new();
    public int MaxVolume { get; set; } = 100;
    public int MaxUtteranceSeconds { get; set; } = 30;
}
