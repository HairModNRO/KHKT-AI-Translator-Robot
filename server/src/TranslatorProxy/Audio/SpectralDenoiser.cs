using System.Numerics;

namespace TranslatorProxy.Audio;

public sealed class SpectralDenoiser(float gainFloorDb = -12f, float alpha = 0.98f)
{
    const int N = 512, Hop = N / 4, Bins = N / 2 + 1;
    static readonly float[] Win = Enumerable.Range(0, N)
        .Select(i => MathF.Sqrt(0.5f - 0.5f * MathF.Cos(2 * MathF.PI * i / N))).ToArray();

    public float[] Process(ReadOnlySpan<float> x)
    {
        int frames = (x.Length + N) / Hop;
        var padded = new float[(frames + 3) * Hop + N];
        x.CopyTo(padded.AsSpan(N - Hop));
        var buf = new Complex[N];

        var pow = new float[frames * Bins];
        for (int f = 0; f < frames; f++)
        {
            Analyze(padded, f, buf);
            for (int k = 0; k < Bins; k++) pow[f * Bins + k] = (float)(buf[k].Real * buf[k].Real + buf[k].Imaginary * buf[k].Imaginary);
        }
        var noise = new double[Bins];
        var col = new double[frames];
        for (int k = 0; k < Bins; k++)
        {
            for (int f = 0; f < frames; f++) col[f] = pow[f * Bins + k];
            noise[k] = Math.Max(Dsp.Percentile(col, 0.20) / 0.2231, 1e-12);
        }

        double gmin = Math.Pow(10, gainFloorDb / 20);
        var prev = new double[Bins];
        var y = new float[padded.Length];
        for (int f = 0; f < frames; f++)
        {
            Analyze(padded, f, buf);
            for (int k = 0; k < Bins; k++)
            {
                double p = pow[f * Bins + k];
                double prio = alpha * prev[k] / noise[k] + (1 - alpha) * Math.Max(p / noise[k] - 1, 0);
                double g = Math.Max(prio / (1 + prio), gmin);
                prev[k] = g * g * p;
                buf[k] *= g;
                if (k > 0 && k < N / 2) buf[N - k] = Complex.Conjugate(buf[k]);
            }
            Fft(buf, inverse: true);
            for (int i = 0; i < N; i++) y[f * Hop + i] += (float)buf[i].Real * Win[i] * 0.5f;
        }
        return y.AsSpan(N - Hop, x.Length).ToArray();
    }

    static void Analyze(float[] padded, int f, Complex[] buf)
    {
        for (int i = 0; i < N; i++) buf[i] = padded[f * Hop + i] * Win[i];
        Fft(buf, inverse: false);
    }

    static void Fft(Complex[] a, bool inverse)
    {
        int n = a.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) (a[i], a[j]) = (a[j], a[i]);
        }
        for (int len = 2; len <= n; len <<= 1)
        {
            double ang = 2 * Math.PI / len * (inverse ? 1 : -1);
            var wl = new Complex(Math.Cos(ang), Math.Sin(ang));
            for (int i = 0; i < n; i += len)
            {
                var w = Complex.One;
                for (int j = 0; j < len / 2; j++)
                {
                    var u = a[i + j];
                    var v = a[i + j + len / 2] * w;
                    a[i + j] = u + v;
                    a[i + j + len / 2] = u - v;
                    w *= wl;
                }
            }
        }
        if (inverse) for (int i = 0; i < n; i++) a[i] /= n;
    }
}
