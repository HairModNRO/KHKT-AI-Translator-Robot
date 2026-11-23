namespace TranslatorProxy.Audio;

public static class SpeakerConditioner
{
    public static short[] Process(short[] pcm, double highPassHz = 200, double peakDbfs = -1)
    {
        if (pcm.Length == 0) return pcm;
        var x = Dsp.ToFloat(pcm);
        Dsp.HighPass(x, highPassHz, Pcm.SampleRate);
        Dsp.Fade(x, Pcm.SampleRate / 200);
        Dsp.Normalize(x, peakDbfs, maxGainDb: 12);
        return Dsp.ToPcm16(x);
    }
}
