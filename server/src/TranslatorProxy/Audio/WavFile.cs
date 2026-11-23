using System.Buffers.Binary;

namespace TranslatorProxy.Audio;

public static class WavFile
{
    public static void Write(string path, ReadOnlySpan<short> pcm, int rate = Pcm.SampleRate) =>
        File.WriteAllBytes(path, ToBytes(pcm, rate));

    public static bool TryParse(byte[] b, out short[] pcm, out int rate)
    {
        pcm = [];
        rate = 0;
        if (b.Length < 12 || !b.AsSpan(0, 4).SequenceEqual("RIFF"u8) || !b.AsSpan(8, 4).SequenceEqual("WAVE"u8)) return false;
        for (int p = 12; p + 8 <= b.Length;)
        {
            int size = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(p + 4));
            if (size < 0 || size > b.Length - p - 8) size = b.Length - p - 8;
            if (b.AsSpan(p, 4).SequenceEqual("fmt "u8) && size >= 16)
                rate = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(p + 12));
            else if (b.AsSpan(p, 4).SequenceEqual("data"u8))
            {
                pcm = Pcm.FromBytes(b.AsSpan(p + 8, size & ~1));
                return rate > 0;
            }
            p += 8 + size + (size & 1);
        }
        return false;
    }

    public static byte[] ToBytes(ReadOnlySpan<short> pcm, int rate = Pcm.SampleRate)
    {
        var bytes = new byte[44 + pcm.Length * 2];
        var h = bytes.AsSpan();
        "RIFF"u8.CopyTo(h);
        BinaryPrimitives.WriteInt32LittleEndian(h[4..], 36 + pcm.Length * 2);
        "WAVEfmt "u8.CopyTo(h[8..]);
        BinaryPrimitives.WriteInt32LittleEndian(h[16..], 16);
        BinaryPrimitives.WriteInt16LittleEndian(h[20..], 1);
        BinaryPrimitives.WriteInt16LittleEndian(h[22..], 1);
        BinaryPrimitives.WriteInt32LittleEndian(h[24..], rate);
        BinaryPrimitives.WriteInt32LittleEndian(h[28..], rate * 2);
        BinaryPrimitives.WriteInt16LittleEndian(h[32..], 2);
        BinaryPrimitives.WriteInt16LittleEndian(h[34..], 16);
        "data"u8.CopyTo(h[36..]);
        BinaryPrimitives.WriteInt32LittleEndian(h[40..], pcm.Length * 2);
        for (int i = 0; i < pcm.Length; i++) BinaryPrimitives.WriteInt16LittleEndian(h[(44 + i * 2)..], pcm[i]);
        return bytes;
    }
}
