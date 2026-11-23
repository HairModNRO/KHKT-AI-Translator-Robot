using System.Text.Json;
using Microsoft.Extensions.Options;
using TranslatorProxy.Pipeline;
using TranslatorProxy.Robots;

namespace TranslatorProxy.Audio;

public sealed class UtteranceDump(IOptions<AudioOptions> options, ILogger<UtteranceDump> log)
{
    readonly string? _dir = options.Value.DumpDir;

    public void Save(string robotId, short[] raw, RobotSettings settings, PipelineResult r)
    {
        if (string.IsNullOrEmpty(_dir)) return;
        _ = Task.Run(() =>
        {
            try
            {
                Directory.CreateDirectory(_dir);
                string p = Path.Combine(_dir, $"{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}_{robotId}");
                WavFile.Write(p + "_raw.wav", raw);
                WavFile.Write(p + "_clean.wav", r.CleanPcm);
                if (r.TtsPcm.Length > 0) WavFile.Write(p + "_tts.wav", r.TtsPcm);
                File.WriteAllText(p + ".json", JsonSerializer.Serialize(new
                {
                    robotId, settings.Direction, settings.Denoise, r.SourceLang, r.SourceText,
                    r.TranslatedText, r.Audio, r.Times, reference = "",
                }));
            }
            catch (Exception ex) { log.LogWarning(ex, "Khong ghi duoc dump audio"); }
        });
    }
}
