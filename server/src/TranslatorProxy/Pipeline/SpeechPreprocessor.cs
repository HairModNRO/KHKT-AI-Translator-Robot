using Microsoft.Extensions.Options;
using TranslatorProxy.Audio;

namespace TranslatorProxy.Pipeline;

public sealed class SpeechPreprocessor(IOptions<AudioOptions> options) : IAudioPreprocessor
{
    const int Fs = Pcm.SampleRate;
    readonly AudioOptions _o = options.Value;

    public PreprocessResult Process(short[] pcm, bool denoise)
    {
        var x = Dsp.ToFloat(pcm);
        double peakDb = Dsp.Db(Dsp.Peak(x)), clippedPct = Dsp.ClippedFraction(x) * 100;
        int runs = _o.Declip ? Dsp.Declip(x) : 0;
        if (_o.HighPassHz > 0) Dsp.HighPass(x, _o.HighPassHz, Fs);

        var (start, len) = Dsp.SpeechRegion(x, Fs, out double floorDb);
        int inMs = Pcm.DurationMs(pcm.Length);
        if (len == 0) return new([], new(inMs, 0, peakDb, clippedPct, runs, floorDb, 0, false));
        if (!_o.TrimSilence) (start, len) = (0, x.Length);

        if (denoise) x = new SpectralDenoiser().Process(x);
        var y = x.AsSpan(start, len);
        Dsp.Fade(y, Fs / 100);
        double gainDb = Dsp.Normalize(y, _o.TargetPeakDbfs, _o.MaxGainDb);
        return new(Dsp.ToPcm16(y), new(inMs, Pcm.DurationMs(len), peakDb, clippedPct, runs, floorDb, gainDb, denoise));
    }
}
