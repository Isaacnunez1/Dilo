namespace Dilo.Core.Audio;

/// <summary>Reads and writes plain PCM WAV files. Used by tests, CI checks and the engine comparison.</summary>
public static class Wav
{
    /// <summary>Samples as -1..1 floats, mixed to mono, and the file's sample rate.</summary>
    public static (float[] Samples, int SampleRate) Read(string path)
    {
        using var r = new BinaryReader(File.OpenRead(path));
        if (new string(r.ReadChars(4)) != "RIFF") throw new InvalidDataException("Not a WAV file.");
        r.ReadInt32();
        if (new string(r.ReadChars(4)) != "WAVE") throw new InvalidDataException("Not a WAV file.");
        int channels = 1, rate = 16000, bits = 16;
        short format = 1;
        while (r.BaseStream.Position < r.BaseStream.Length)
        {
            var id = new string(r.ReadChars(4));
            var size = r.ReadInt32();
            if (id == "fmt ")
            {
                format = r.ReadInt16(); channels = r.ReadInt16(); rate = r.ReadInt32();
                r.ReadInt32(); r.ReadInt16(); bits = r.ReadInt16();
                r.BaseStream.Seek(size - 16, SeekOrigin.Current);
            }
            else if (id == "data")
            {
                var bytes = r.ReadBytes(size);
                return (Decode(bytes, format, channels, bits), rate);
            }
            else r.BaseStream.Seek(size + (size & 1), SeekOrigin.Current);
        }
        throw new InvalidDataException("The WAV file has no sound in it.");
    }

    private static float[] Decode(byte[] bytes, short format, int channels, int bits)
    {
        var frameBytes = channels * bits / 8;
        var frames = bytes.Length / frameBytes;
        var result = new float[frames];
        for (var i = 0; i < frames; i++)
        {
            float sum = 0;
            for (var c = 0; c < channels; c++)
            {
                var o = i * frameBytes + c * bits / 8;
                sum += (format, bits) switch
                {
                    (1, 16) => BitConverter.ToInt16(bytes, o) / 32768f,
                    (3, 32) => BitConverter.ToSingle(bytes, o),
                    (1, 32) => BitConverter.ToInt32(bytes, o) / 2147483648f,
                    (1, 8) => (bytes[o] - 128) / 128f,
                    _ => throw new NotSupportedException($"WAV format {format}/{bits}-bit isn't supported."),
                };
            }
            result[i] = sum / channels;
        }
        return result;
    }

    /// <summary>Changes the sample rate (simple linear steps; fine for speech going to 16 kHz).</summary>
    public static float[] Resample(float[] samples, int from, int to)
    {
        if (from == to) return samples;
        var n = (int)((long)samples.Length * to / from);
        var result = new float[n];
        var step = (double)from / to;
        for (var i = 0; i < n; i++)
        {
            var pos = i * step;
            var j = (int)pos;
            var frac = (float)(pos - j);
            var a = samples[Math.Min(j, samples.Length - 1)];
            var b = samples[Math.Min(j + 1, samples.Length - 1)];
            result[i] = a + (b - a) * frac;
        }
        return result;
    }

    public static float[] Read16k(string path)
    {
        var (s, rate) = Read(path);
        return Resample(s, rate, 16000);
    }

    public static void Write(string path, float[] samples, int sampleRate = 16000)
    {
        using var w = new BinaryWriter(File.Create(path));
        var data = samples.Length * 2;
        w.Write("RIFF"u8); w.Write(36 + data); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(sampleRate); w.Write(sampleRate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(data);
        foreach (var s in samples) w.Write((short)Math.Clamp(s * 32767f, -32768f, 32767f));
    }
}
