using System.Text.Json;
using TranslatorProxy.Robots;

namespace TranslatorProxy.Protocol;

public sealed record ClientMessage(string Type, string? Fw, string? Codec = null, int Buf = 0, string? Boot = null);

public static class ClientMessageParser
{
    public static ClientMessage? Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (!root.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String) return null;
            string? fw = root.TryGetProperty("fw", out var f) && f.ValueKind == JsonValueKind.String ? f.GetString() : null;
            string? codec = root.TryGetProperty("codec", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
            int buf = root.TryGetProperty("buf", out var b) && b.ValueKind == JsonValueKind.Number && b.TryGetInt32(out int v) ? v : 0;
            string? boot = root.TryGetProperty("boot", out var bt) && bt.ValueKind == JsonValueKind.String ? bt.GetString() : null;
            return new ClientMessage(type.GetString()!, fw, codec, buf, boot);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

public static class ServerMessages
{
    public static string Config(RobotSettings s) =>
        JsonSerializer.Serialize(new { type = "config", volume = s.Volume, dir = s.Direction, denoise = s.Denoise });

    public static string State(string state) => JsonSerializer.Serialize(new { type = "state", state });

    public static string TtsStart(int rate, string? codec = null) => codec is null
        ? JsonSerializer.Serialize(new { type = "tts_start", rate })
        : JsonSerializer.Serialize(new { type = "tts_start", rate, codec });

    public static string TtsEnd() => """{"type":"tts_end"}""";

    public static string Error(string msg) => JsonSerializer.Serialize(new { type = "error", msg });
}
