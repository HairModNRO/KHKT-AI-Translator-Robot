using System.Buffers.Binary;
using System.Text;

namespace FakeRobot;

static class Wav
{
    public const int SampleRate = 16000;

    public static short[] Read(string path)
    {
        var b = File.ReadAllBytes(path);
        if (b.Length < 12 || Encoding.ASCII.GetString(b, 0, 4) != "RIFF" || Encoding.ASCII.GetString(b, 8, 4) != "WAVE")
            throw new InvalidDataException("Khong phai file WAV");
        int pos = 12, rate = 0;
        short channels = 0, bits = 0;
        while (pos + 8 <= b.Length)
        {
            string id = Encoding.ASCII.GetString(b, pos, 4);
            int size = BitConverter.ToInt32(b, pos + 4);
            int body = pos + 8;
            if (id == "fmt ")
            {
                channels = BitConverter.ToInt16(b, body + 2);
                rate = BitConverter.ToInt32(b, body + 4);
                bits = BitConverter.ToInt16(b, body + 14);
            }
            else if (id == "data")
            {
                if (channels != 1 || rate != SampleRate || bits != 16)
                    throw new InvalidDataException($"Can WAV 16000 Hz mono 16-bit, file la {rate} Hz {channels} kenh {bits}-bit");
                int n = Math.Min(size, b.Length - body) / 2;
                var s = new short[n];
                for (int i = 0; i < n; i++) s[i] = BitConverter.ToInt16(b, body + i * 2);
                return s;
            }
            pos = body + size + (size & 1);
        }
        throw new InvalidDataException("WAV khong co chunk data");
    }

    public static void Write(string path, byte[] pcm)
    {
        using var w = new BinaryWriter(File.Create(path));
        w.Write("RIFF"u8);
        w.Write(36 + pcm.Length);
        w.Write("WAVE"u8);
        w.Write("fmt "u8);
        w.Write(16);
        w.Write((short)1);
        w.Write((short)1);
        w.Write(SampleRate);
        w.Write(SampleRate * 2);
        w.Write((short)2);
        w.Write((short)16);
        w.Write("data"u8);
        w.Write(pcm.Length);
        w.Write(pcm);
    }

    public static short[] Tone(double hz, double seconds)
    {
        var s = new short[(int)(seconds * SampleRate)];
        for (int i = 0; i < s.Length; i++)
            s[i] = (short)(0.3 * short.MaxValue * Math.Sin(2 * Math.PI * hz * i / SampleRate));
        return s;
    }

    public static byte[] ToBytes(short[] samples)
    {
        var bytes = new byte[samples.Length * 2];
        for (int i = 0; i < samples.Length; i++)
            BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(i * 2, 2), samples[i]);
        return bytes;
    }
}
