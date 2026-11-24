namespace TranslatorProxy.Robots;

public sealed record RobotSettings(string Direction, bool Denoise, int Volume, string Target = "en")
{
    public static readonly RobotSettings Default = new("auto", false, 100);

    public string? ForcedSourceLang => Direction == "from-vi" ? "vi" : null;

    public string? ViEnSourceLang => Direction switch
    {
        "from-vi" => "vi",
        "to-vi" when Target == "en" => "en",
        _ => null,
    };

    public static string? NormalizeDirection(string? direction) => direction switch
    {
        "auto" or "from-vi" or "to-vi" => direction,
        "vi-en" => "from-vi",
        "en-vi" => "to-vi",
        _ => null,
    };

    public RobotSettings Clamp(int maxVolume) => this with
    {
        Direction = NormalizeDirection(Direction) ?? "auto",
        Target = Languages.IsGuest(Target) ? Target : "en",
        Volume = Math.Clamp(Volume, 0, maxVolume),
    };
}
