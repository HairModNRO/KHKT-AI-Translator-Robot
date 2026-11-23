using System.Text;

namespace TranslatorProxy.Pipeline.Offline;

public static class PhraseText
{
    public static string Normalize(string text)
    {
        var t = text.Normalize(NormalizationForm.FormC).ToLowerInvariant();
        var sb = new StringBuilder(t.Length);
        bool gap = false;
        foreach (var r in t.EnumerateRunes())
        {
            if (Rune.IsLetter(r) || Rune.IsNumber(r))
            {
                if (gap && sb.Length > 0) sb.Append(' ');
                sb.Append(r.ToString());
                gap = false;
            }
            else gap = true;
        }
        return sb.ToString();
    }

    public static double Similarity(string a, string b)
    {
        int max = Math.Max(a.Length, b.Length);
        if (max == 0) return 1.0;
        var prev = new int[b.Length + 1];
        var cur = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++) prev[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            for (int j = 1; j <= b.Length; j++)
                cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            (prev, cur) = (cur, prev);
        }
        return 1.0 - (double)prev[b.Length] / max;
    }
}
