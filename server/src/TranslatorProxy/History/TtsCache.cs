using TranslatorProxy.Audio;
using TranslatorProxy.Pipeline;

namespace TranslatorProxy.History;

public sealed class TtsCache(HistoryDb db, Func<string, string> voiceFor, ILogger<TtsCache> log)
{
    public TtsAudio? TryGet(string text, string lang)
    {
        string voice = voiceFor(lang);
        try
        {
            var pcm = db.FindTts(text, lang, voice);
            if (pcm is null) return null;
            log.LogInformation("TTS cache hit: {Lang} \"{Text}\"", lang, text);
            return new TtsAudio(pcm, Pcm.SampleRate, voice);
        }
        catch (Exception ex)
        {
            log.LogWarning("Doc cache TTS loi: {Message}", ex.Message);
            return null;
        }
    }

    public void Put(string text, string lang, TtsAudio audio)
    {
        if (audio.Voice is null || audio.Voice != voiceFor(lang) || audio.SampleRate != Pcm.SampleRate) return;
        try { db.PutTts(text, lang, audio.Voice, audio.Pcm); }
        catch (Exception ex) { log.LogWarning("Ghi cache TTS loi: {Message}", ex.Message); }
    }
}
