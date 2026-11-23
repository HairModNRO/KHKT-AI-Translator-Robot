namespace TranslatorProxy.Robots;

public sealed record RobotSettings(string Direction, bool Denoise, int Volume)
{
    public static readonly RobotSettings Default = new("auto", false, 100);

    public string? ForcedSourceLang => Direction == "auto" ? null : Direction[..2];

    public static string OtherLang(string lang) => lang == "vi" ? "en" : "vi";

    public RobotSettings Clamp(int maxVolume) => this with
    {
        Direction = Direction is "auto" or "vi-en" or "en-vi" ? Direction : "auto",
        Volume = Math.Clamp(Volume, 0, maxVolume),
    };
}
