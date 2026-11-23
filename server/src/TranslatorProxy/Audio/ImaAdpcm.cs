namespace TranslatorProxy.Audio;

public static class ImaAdpcm
{
    static readonly int[] Steps =
    [
        7, 8, 9, 10, 11, 12, 13, 14, 16, 17, 19, 21, 23, 25, 28, 31, 34, 37, 41, 45, 50, 55, 60, 66, 73, 80, 88, 97,
        107, 118, 130, 143, 157, 173, 190, 209, 230, 253, 279, 307, 337, 371, 408, 449, 494, 544, 598, 658, 724, 796,
        876, 963, 1060, 1166, 1282, 1411, 1552, 1707, 1878, 2066, 2272, 2499, 2749, 3024, 3327, 3660, 4026, 4428,
        4871, 5358, 5894, 6484, 7132, 7845, 8630, 9493, 10442, 11487, 12635, 13899, 15289, 16818, 18500, 20350,
        22385, 24623, 27086, 29794, 32767,
    ];

    static readonly int[] IndexShift = [-1, -1, -1, -1, 2, 4, 6, 8];

    public static byte[] Encode(ReadOnlySpan<short> pcm)
    {
        var o = new byte[(pcm.Length + 1) / 2];
        int pred = 0, idx = 0;
        for (int i = 0; i < pcm.Length; i++)
        {
            int step = Steps[idx], diff = pcm[i] - pred, code = 0;
            if (diff < 0) { code = 8; diff = -diff; }
            if (diff >= step) { code |= 4; diff -= step; }
            if (diff >= step >> 1) { code |= 2; diff -= step >> 1; }
            if (diff >= step >> 2) code |= 1;
            Next(ref pred, ref idx, code);
            o[i >> 1] |= (byte)((i & 1) == 0 ? code : code << 4);
        }
        return o;
    }

    public static short[] Decode(ReadOnlySpan<byte> data)
    {
        var o = new short[data.Length * 2];
        int pred = 0, idx = 0;
        for (int i = 0; i < data.Length; i++)
        {
            o[2 * i] = Next(ref pred, ref idx, data[i] & 15);
            o[2 * i + 1] = Next(ref pred, ref idx, data[i] >> 4);
        }
        return o;
    }

    static short Next(ref int pred, ref int idx, int code)
    {
        int step = Steps[idx], d = step >> 3;
        if ((code & 4) != 0) d += step;
        if ((code & 2) != 0) d += step >> 1;
        if ((code & 1) != 0) d += step >> 2;
        pred = Math.Clamp((code & 8) != 0 ? pred - d : pred + d, -32768, 32767);
        idx = Math.Clamp(idx + IndexShift[code & 7], 0, 88);
        return (short)pred;
    }
}
