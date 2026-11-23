namespace TranslatorProxy.Audio;

public sealed class AudioOptions
{
    public double HighPassHz { get; set; } = 120;
    public bool Declip { get; set; } = true;
    public bool TrimSilence { get; set; } = true;
    public double TargetPeakDbfs { get; set; } = -3;
    public double MaxGainDb { get; set; } = 20;
    public string? DumpDir { get; set; }
    public double TtsSpeed { get; set; } = 1.0;
}
