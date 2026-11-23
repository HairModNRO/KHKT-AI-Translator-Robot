using TranslatorProxy.Audio;
using TranslatorProxy.Pipeline;

namespace TranslatorProxy.Tests;

static class Sig
{
    public const int Fs = 16000;

    public static float[] Sine(double hz, double amp, double seconds) =>
        Enumerable.Range(0, (int)(seconds * Fs)).Select(i => (float)(amp * Math.Sin(2 * Math.PI * hz * i / Fs))).ToArray();

    public static float[] Noise(double seconds, double rmsDbfs, int seed = 1)
    {
        var r = new Random(seed);
        var x = Enumerable.Range(0, (int)(seconds * Fs)).Select(_ => (float)(r.NextDouble() * 2 - 1)).ToArray();
        Scale(x, rmsDbfs);
        return x;
    }

    public static float[] Voice(double seconds, double peak)
    {
        var x = new float[(int)(seconds * Fs)];
        for (int i = 0; i < x.Length; i++)
        {
            double t = (double)i / Fs, s = 0;
            for (int h = 1; h * 150 < 7000; h++)
                s += (Math.Exp(-Math.Pow((h * 150 - 700) / 200.0, 2)) + 0.5 * Math.Exp(-Math.Pow((h * 150 - 1800) / 300.0, 2)) + 0.02)
                     * Math.Sin(2 * Math.PI * h * 150 * t);
            x[i] = (float)(s * Math.Max(0, Math.Sin(2 * Math.PI * 4 * t)));
        }
        float p = Dsp.Peak(x);
        for (int i = 0; i < x.Length; i++) x[i] *= (float)(peak / p);
        return x;
    }

    public static void Scale(float[] x, double rmsDbfs)
    {
        double rms = Math.Sqrt(x.Average(v => (double)v * v));
        float g = (float)(Math.Pow(10, rmsDbfs / 20) / rms);
        for (int i = 0; i < x.Length; i++) x[i] *= g;
    }

    public static float[] Concat(params float[][] parts) => parts.SelectMany(p => p).ToArray();
    public static float[] Add(float[] a, float[] b) => a.Zip(b, (p, q) => p + q).ToArray();
    public static double Rms(ReadOnlySpan<float> x) { double s = 0; foreach (var v in x) s += v * v; return Math.Sqrt(s / x.Length); }
    public static double Corr(float[] a, float[] b)
    {
        double ab = 0, aa = 0, bb = 0;
        for (int i = 0; i < a.Length; i++) { ab += a[i] * b[i]; aa += a[i] * a[i]; bb += b[i] * b[i]; }
        return ab / Math.Sqrt(aa * bb);
    }
}

public class DspTests
{
    [Fact]
    public void HighPass_Removes50HzAndDc_Keeps1kHz()
    {
        var lf = Sig.Add(Sig.Sine(50, 0.5, 1), Enumerable.Repeat(0.2f, 16000).ToArray());
        Dsp.HighPass(lf, 120, Sig.Fs);
        Assert.True(Dsp.Db(Sig.Rms(lf.AsSpan(8000))) < -38);

        var hf = Sig.Sine(1000, 0.5, 1);
        Dsp.HighPass(hf, 120, Sig.Fs);
        Assert.InRange(Dsp.Db(Sig.Rms(hf.AsSpan(8000))) - Dsp.Db(0.5 / Math.Sqrt(2)), -0.1, 0.1);
    }

    [Theory]
    [InlineData(1.15)]
    [InlineData(1.6)]
    public void Declip_RestoresClippedSine(double amp)
    {
        var truth = Sig.Sine(300, amp, 0.1);
        var x = Dsp.ToFloat(Dsp.ToPcm16(truth));
        double before = truth.Zip(x, (a, b) => (double)(a - b) * (a - b)).Sum();
        Assert.True(Dsp.Declip(x) > 0);
        double after = truth.Zip(x, (a, b) => (double)(a - b) * (a - b)).Sum();
        Assert.True(10 * Math.Log10(after / before) < -15);
        Assert.True(Dsp.Peak(x) > 1.05);
    }

    [Fact]
    public void Declip_LeavesUnclippedSignalAlone()
    {
        var x = Sig.Sine(300, 0.9, 0.1);
        var copy = (float[])x.Clone();
        Assert.Equal(0, Dsp.Declip(x));
        Assert.Equal(copy, x);
    }

    [Fact]
    public void SpeechRegion_FindsVoiceBetweenSilences()
    {
        var x = Sig.Add(Sig.Concat(new float[16000], Sig.Voice(1, 0.3), new float[16000]), Sig.Noise(3, -62));
        var (start, len) = Dsp.SpeechRegion(x, Sig.Fs, out _);
        Assert.InRange(start, 16000 - 4000, 16000);
        Assert.InRange(start + len, 32000, 32000 + 6000);
    }

    [Theory]
    [InlineData(-62)]
    [InlineData(-35)]
    public void SpeechRegion_NoiseOnly_IsNoSpeech(double noiseDb)
    {
        var (_, len) = Dsp.SpeechRegion(Sig.Noise(2, noiseDb), Sig.Fs, out _);
        Assert.Equal(0, len);
    }

    [Fact]
    public void SpeechRegion_TooShortBlip_IsNoSpeech()
    {
        var x = Sig.Add(Sig.Concat(new float[8000], Sig.Sine(1000, 0.5, 0.1), new float[8000]), Sig.Noise(1.1, -62));
        Assert.Equal(0, Dsp.SpeechRegion(x, Sig.Fs, out _).Length);
    }

    [Fact]
    public void Denoiser_ImprovesSnr_WithoutDamagingVoice()
    {
        var voice = Sig.Concat(new float[8000], Sig.Voice(2, 0.3), new float[8000]);
        var noisy = Sig.Add(voice, Sig.Noise(3, -35));
        var outp = new SpectralDenoiser().Process(noisy);

        double residualBefore = Sig.Rms(noisy.AsSpan(0, 8000)), residualAfter = Sig.Rms(outp.AsSpan(0, 8000));
        System.Console.WriteLine($"pause {Dsp.Db(residualAfter) - Dsp.Db(residualBefore):F1} dB, corr {Sig.Corr(voice, noisy):F4} -> {Sig.Corr(voice, outp):F4}");
        Assert.True(Dsp.Db(residualAfter) - Dsp.Db(residualBefore) < -6);
        Assert.True(Sig.Corr(voice, outp) > Sig.Corr(voice, noisy));
    }

    [Fact]
    public void Denoiser_CleanVoice_IsNearlyUntouched()
    {
        var voice = Sig.Add(Sig.Voice(2, 0.3), Sig.Noise(2, -70));
        var outp = new SpectralDenoiser().Process(voice);
        System.Console.WriteLine($"clean corr {Sig.Corr(voice, outp):F4}");
        Assert.True(Sig.Corr(voice, outp) > 0.99);
    }
}

public class SpeechPreprocessorTests
{
    static short[] Pcm16(float[] x) => Dsp.ToPcm16(x);

    [Fact]
    public void Silence_ReturnsNoSpeech()
    {
        var r = new SpeechPreprocessor(Microsoft.Extensions.Options.Options.Create(new AudioOptions())).Process(Pcm16(Sig.Noise(1, -62)), denoise: false);
        Assert.True(r.Stats.NoSpeech);
        Assert.Empty(r.Pcm);
    }

    [Fact]
    public void Empty_ReturnsNoSpeech()
    {
        var r = new SpeechPreprocessor(Microsoft.Extensions.Options.Options.Create(new AudioOptions())).Process([], denoise: true);
        Assert.True(r.Stats.NoSpeech);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Speech_IsTrimmedAndNormalised(bool denoise)
    {
        var x = Sig.Add(Sig.Concat(new float[16000], Sig.Voice(1, 0.1), new float[16000]), Sig.Noise(3, -60));
        var r = new SpeechPreprocessor(Microsoft.Extensions.Options.Options.Create(new AudioOptions())).Process(Pcm16(x), denoise);
        Assert.False(r.Stats.NoSpeech);
        Assert.InRange(r.Pcm.Length, 16000, 16000 + 9000);
        Assert.InRange(r.Pcm.Max(s => Math.Abs((int)s)), 22000, 23500);
        Assert.Equal(denoise, r.Stats.Denoised);
    }

    [Fact]
    public void ClippedInput_IsReported_AndOutputDoesNotClip()
    {
        var x = Sig.Concat(new float[4000], Sig.Voice(1, 1.4), new float[4000]);
        var r = new SpeechPreprocessor(Microsoft.Extensions.Options.Options.Create(new AudioOptions())).Process(Pcm16(x), denoise: false);
        Assert.True(r.Stats.ClippedPct > 0.5);
        Assert.True(r.Stats.DeclippedRuns > 0);
        Assert.True(r.Pcm.Max(s => Math.Abs((int)s)) < 32000);
    }
}


public class TimeStretchTests
{
    static short[] Tone(double hz, int samples) =>
        Enumerable.Range(0, samples).Select(i => (short)(12000 * Math.Sin(2 * Math.PI * hz * i / 16000))).ToArray();

    static double ZeroCrossingHz(short[] x, int from, int to)
    {
        int z = 0;
        for (int i = from + 1; i < to; i++) if ((x[i - 1] < 0) != (x[i] < 0)) z++;
        return z / 2.0 * 16000 / (to - from);
    }

    [Fact]
    public void Speed08_LengthensBy25Percent_KeepsPitchAndLevel()
    {
        var x = Tone(440, 16000);
        var y = Dsp.TimeStretch(x, 0.8);

        Assert.InRange(y.Length, 19500, 20500);
        Assert.InRange(ZeroCrossingHz(y, 2000, 18000), 430, 450);
        double peak = y.Skip(2000).Take(16000).Max(v => Math.Abs((int)v));
        Assert.InRange(peak, 10500, 13000);
    }

    [Fact]
    public void Speed1_ReturnsCopy()
    {
        var x = Tone(440, 4000);
        Assert.Equal(x, Dsp.TimeStretch(x, 1.0));
    }
}
