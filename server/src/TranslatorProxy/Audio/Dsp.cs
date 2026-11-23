namespace TranslatorProxy.Audio;

public static class Dsp
{
    public const float ClipLevel = 32700f / 32768f;

    public static float[] ToFloat(ReadOnlySpan<short> pcm)
    {
        var x = new float[pcm.Length];
        for (int i = 0; i < x.Length; i++) x[i] = pcm[i] / 32768f;
        return x;
    }

    public static short[] ToPcm16(ReadOnlySpan<float> x)
    {
        var y = new short[x.Length];
        for (int i = 0; i < y.Length; i++)
            y[i] = (short)Math.Clamp(MathF.Round(x[i] * 32768f), -32768f, 32767f);
        return y;
    }

    public static short[] Resample(ReadOnlySpan<short> pcm, int from, int to)
    {
        if (from == to) return pcm.ToArray();
        const int half = 16;
        double step = (double)from / to;
        double fc = 0.45 * Math.Min(from, to) / from;
        var y = new float[(int)((long)pcm.Length * to / from)];
        for (int n = 0; n < y.Length; n++)
        {
            double t = n * step, acc = 0;
            int c = (int)Math.Floor(t);
            for (int i = Math.Max(0, c - half + 1); i <= Math.Min(pcm.Length - 1, c + half); i++)
            {
                double d = t - i;
                double w = 0.42 + 0.5 * Math.Cos(Math.PI * d / half) + 0.08 * Math.Cos(2 * Math.PI * d / half);
                double sinc = d == 0 ? 2 * fc : Math.Sin(2 * Math.PI * fc * d) / (Math.PI * d);
                acc += pcm[i] / 32768.0 * sinc * w;
            }
            y[n] = (float)acc;
        }
        return ToPcm16(y);
    }

    public static short[] TimeStretch(ReadOnlySpan<short> pcm, double speed, int fs = Pcm.SampleRate)
    {
        if (Math.Abs(speed - 1) < 1e-3 || pcm.Length == 0) return pcm.ToArray();
        int n = fs * 30 / 1000, hs = n / 2, tol = fs * 8 / 1000;
        double ha = hs * speed;
        var x = ToFloat(pcm);
        var win = new float[n];
        for (int i = 0; i < n; i++) win[i] = 0.5f - 0.5f * MathF.Cos(2 * MathF.PI * i / n);
        int frames = (int)((x.Length - n) / ha) + 1;
        if (frames < 2) return pcm.ToArray();
        var y = new float[(frames - 1) * hs + n];
        var norm = new float[y.Length];
        int prev = 0;
        for (int k = 0; k < frames; k++)
        {
            int center = (int)Math.Round(k * ha), pos = center;
            if (k > 0)
            {
                int natural = prev + hs;
                double best = double.NegativeInfinity;
                for (int d = -tol; d <= tol; d++)
                {
                    int c = center + d;
                    if (c < 0 || c + n > x.Length || natural + n > x.Length) continue;
                    double s = 0;
                    for (int i = 0; i < n; i += 2) s += x[c + i] * x[natural + i];
                    if (s > best) { best = s; pos = c; }
                }
            }
            pos = Math.Clamp(pos, 0, x.Length - n);
            int o = k * hs;
            for (int i = 0; i < n; i++)
            {
                y[o + i] += x[pos + i] * win[i];
                norm[o + i] += win[i];
            }
            prev = pos;
        }
        for (int i = 0; i < y.Length; i++) if (norm[i] > 1e-3f) y[i] /= norm[i];
        return ToPcm16(y);
    }

    public static double Db(double amplitude) => 20 * Math.Log10(Math.Max(amplitude, 1e-9));

    public static float Peak(ReadOnlySpan<float> x)
    {
        float p = 0;
        foreach (var v in x) p = MathF.Max(p, MathF.Abs(v));
        return p;
    }

    public static double ClippedFraction(ReadOnlySpan<float> x)
    {
        if (x.Length == 0) return 0;
        int n = 0;
        foreach (var v in x) if (MathF.Abs(v) >= ClipLevel) n++;
        return (double)n / x.Length;
    }

    public static void HighPass(Span<float> x, double fc, int fs)
    {
        Biquad.HighPass(fc, 0.54119610, fs).Run(x);
        Biquad.HighPass(fc, 1.30656296, fs).Run(x);
    }

    public static int Declip(Span<float> x, int maxRun = 48)
    {
        int fixedRuns = 0;
        for (int i = 2; i < x.Length - 2; i++)
        {
            if (MathF.Abs(x[i]) < ClipLevel) continue;
            float sign = MathF.Sign(x[i]);
            int a = i - 1, b = i;
            while (b < x.Length - 1 && MathF.Abs(x[b]) >= ClipLevel && MathF.Sign(x[b]) == sign) b++;
            if (b - i <= maxRun && b < x.Length - 1)
            {
                float len = b - a, y0 = x[a], y1 = x[b];
                float m0 = (x[a] - x[a - 1]) * len, m1 = (x[b + 1] - x[b]) * len;
                for (int k = i; k < b; k++)
                {
                    float t = (k - a) / len, t2 = t * t, t3 = t2 * t;
                    float v = (2 * t3 - 3 * t2 + 1) * y0 + (t3 - 2 * t2 + t) * m0
                            + (-2 * t3 + 3 * t2) * y1 + (t3 - t2) * m1;
                    x[k] = sign > 0 ? MathF.Max(v, x[k]) : MathF.Min(v, x[k]);
                }
                fixedRuns++;
            }
            i = b;
        }
        return fixedRuns;
    }

    public static double[] FrameDb(ReadOnlySpan<float> x, int frame)
    {
        var e = new double[x.Length / frame];
        for (int f = 0; f < e.Length; f++)
        {
            double s = 0;
            foreach (var v in x.Slice(f * frame, frame)) s += v * v;
            e[f] = 10 * Math.Log10(s / frame + 1e-12);
        }
        return e;
    }

    public static double Percentile(ReadOnlySpan<double> v, double p)
    {
        if (v.Length == 0) return -120;
        var c = v.ToArray();
        Array.Sort(c);
        return c[(int)Math.Clamp(p * (c.Length - 1), 0, c.Length - 1)];
    }

    public static (int Start, int Length) SpeechRegion(ReadOnlySpan<float> x, int fs, out double noiseFloorDb,
        double marginDb = 12, double minSpeechMs = 200, int padPreMs = 200, int padPostMs = 300)
    {
        int frame = fs / 50;
        var e = FrameDb(x, frame);
        noiseFloorDb = Percentile(e, 0.10);
        double thr = Math.Max(Math.Min(noiseFloorDb, -45) + marginDb, -55);
        int first = -1, last = -1, voiced = 0;
        for (int f = 0; f < e.Length; f++)
        {
            if (e[f] < thr) continue;
            voiced++;
            if (first < 0) first = f;
            last = f;
        }
        if (first < 0 || voiced * 20 < minSpeechMs) return (0, 0);
        int start = Math.Max(0, first * frame - padPreMs * fs / 1000);
        int end = Math.Min(x.Length, (last + 1) * frame + padPostMs * fs / 1000);
        return (start, end - start);
    }

    public static double Normalize(Span<float> x, double targetDbfs, double maxGainDb)
    {
        float peak = Peak(x);
        if (peak <= 0) return 0;
        double gainDb = Math.Min(targetDbfs - Db(peak), maxGainDb);
        float g = (float)Math.Pow(10, gainDb / 20);
        for (int i = 0; i < x.Length; i++) x[i] *= g;
        return gainDb;
    }

    public static void Fade(Span<float> x, int n)
    {
        n = Math.Min(n, x.Length / 2);
        for (int i = 0; i < n; i++)
        {
            float g = 0.5f - 0.5f * MathF.Cos(MathF.PI * i / n);
            x[i] *= g;
            x[^(i + 1)] *= g;
        }
    }
}

public struct Biquad
{
    double _b0, _b1, _b2, _a1, _a2, _z1, _z2;

    public static Biquad HighPass(double fc, double q, int fs)
    {
        double w = 2 * Math.PI * fc / fs, cw = Math.Cos(w), alpha = Math.Sin(w) / (2 * q), a0 = 1 + alpha;
        return new Biquad
        {
            _b0 = (1 + cw) / 2 / a0, _b1 = -(1 + cw) / a0, _b2 = (1 + cw) / 2 / a0,
            _a1 = -2 * cw / a0, _a2 = (1 - alpha) / a0,
        };
    }

    public void Run(Span<float> x)
    {
        for (int i = 0; i < x.Length; i++)
        {
            double v = x[i], y = _b0 * v + _z1;
            _z1 = _b1 * v - _a1 * y + _z2;
            _z2 = _b2 * v - _a2 * y;
            x[i] = (float)y;
        }
    }
}
