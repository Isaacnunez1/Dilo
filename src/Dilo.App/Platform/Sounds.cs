using System.Media;

namespace Dilo.App.Platform;

/// <summary>Two soft tones, made in memory: rising when Dilo starts listening, falling when it stops.</summary>
internal static class Sounds
{
    private static readonly SoundPlayer StartPlayer = new(Tone(620, 880));
    private static readonly SoundPlayer StopPlayer = new(Tone(880, 620));

    public static void Start() => Play(StartPlayer);
    public static void Stop() => Play(StopPlayer);

    private static void Play(SoundPlayer p)
    {
        try { p.Stream!.Position = 0; p.Play(); } catch (InvalidOperationException) { } catch (TimeoutException) { }
    }

    /// <summary>A 90 ms glide from one pitch to another, quiet, with soft edges.</summary>
    private static MemoryStream Tone(double from, double to)
    {
        const int rate = 44100;
        var n = rate * 90 / 1000;
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write("RIFF"u8); w.Write(36 + n * 2); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(n * 2);
        double phase = 0;
        for (var i = 0; i < n; i++)
        {
            var t = (double)i / n;
            var f = from + (to - from) * t;
            phase += 2 * Math.PI * f / rate;
            var env = Math.Sin(Math.PI * t); // fades in and out
            w.Write((short)(Math.Sin(phase) * env * 0.12 * short.MaxValue));
        }
        w.Flush();
        ms.Position = 0;
        return ms;
    }
}
