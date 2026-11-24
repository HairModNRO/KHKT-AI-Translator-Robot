namespace TranslatorProxy.Robots;

public static class Languages
{
    public static readonly IReadOnlyDictionary<string, string> Guests = new Dictionary<string, string>
    {
        ["en"] = "English",
        ["zh"] = "Chinese",
        ["ja"] = "Japanese",
        ["ko"] = "Korean",
        ["fr"] = "French",
        ["de"] = "German",
        ["es"] = "Spanish",
        ["ru"] = "Russian",
        ["th"] = "Thai",
        ["id"] = "Indonesian",
        ["hi"] = "Hindi",
        ["ar"] = "Arabic",
        ["it"] = "Italian",
        ["pt"] = "Portuguese",
    };

    public static bool IsGuest(string? code) => code is not null && Guests.ContainsKey(code);

    public static bool IsSpeakable(string? code) => code == "vi" || IsGuest(code);

    public static string EnglishName(string code) => Guests.GetValueOrDefault(code, code);

    public static string Code(string lang)
    {
        string c = lang.Split('-', '_')[0].Trim().ToLowerInvariant();
        if (c == "vie") return "vi";
        return c.Length is 2 or 3 && c.All(char.IsAsciiLetterLower) ? c : "und";
    }

    public static string Destination(string source, string target) => source == "vi" ? target : "vi";

    public static bool IsViEn(string source, string target) => (source, target) is ("vi", "en") or ("en", "vi");

    public static void RequireViEnOffline(string lang)
    {
        if (lang is not ("vi" or "en"))
            throw new NotSupportedException($"mất kết nối dịch vụ trực tuyến; chế độ offline chỉ hỗ trợ Việt – Anh (ngôn ngữ {lang})");
    }

    public static void RequireViEn(string lang)
    {
        if (lang is not ("vi" or "en")) throw new NotSupportedException($"ngôn ngữ {lang} chưa hỗ trợ ở chế độ này");
    }
}
