namespace TranslatorProxy.Robots;

public sealed record RobotSettings(string Direction, bool Denoise, int Volume, string Target = "en", string PairA = "vi", string PairB = "en")
{
    public static readonly RobotSettings Default = new("auto", false, 100);

    public static string? NormalizeDirection(string? direction) => direction switch
    {
        "auto" or "from-vi" or "pair" => direction,
        "vi-en" => "from-vi",
        "en-vi" or "to-vi" => "auto",
        _ => null,
    };

    public static bool IsPair(string? a, string? b) => Languages.IsSpeakable(a) && Languages.IsSpeakable(b) && a != b;

    public string Destination(string source) => Direction switch
    {
        "from-vi" => source == "vi" ? Target : "vi",
        "pair" => source == PairA ? PairB : PairA,
        _ => source == "vi" ? "en" : "vi",
    };

    public RobotSettings Clamp(int maxVolume)
    {
        bool pair = IsPair(PairA, PairB);
        return this with
        {
            Direction = NormalizeDirection(Direction) ?? "auto",
            Target = Languages.IsGuest(Target) ? Target : "en",
            PairA = pair ? PairA : "vi",
            PairB = pair ? PairB : "en",
            Volume = Math.Clamp(Volume, 0, maxVolume),
        };
    }
}
