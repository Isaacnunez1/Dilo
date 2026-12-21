using SherpaOnnx;

namespace Dilo.Core.Speech;

/// <summary>
/// Finds the parts of a recording where someone is talking (Silero voice detection), so silence, breaths and
/// keyboard clicks before and after aren't sent to the engine. It also cuts long talks into pieces of at most
/// <see cref="MaxPieceSeconds"/>, which Whisper needs and which keeps memory low.
/// </summary>
public sealed class SpeechFinder : IDisposable
{
    public const float MaxPieceSeconds = 20f;
    private const int Window = 512; // Silero's frame at 16 kHz
    private const int PadBefore = Transcriber.SampleRate * 2 / 10;  // 0.2 s
    private const int PadAfter = Transcriber.SampleRate * 3 / 10;   // 0.3 s

    private readonly VadModelConfig _config;
    private readonly object _gate = new();

    public SpeechFinder(string sileroModelPath)
    {
        if (!File.Exists(sileroModelPath)) throw new FileNotFoundException("Dilo's voice detector is missing. Reinstall Dilo.", sileroModelPath);
        _config = new VadModelConfig();
        _config.SileroVad.Model = sileroModelPath;
        _config.SileroVad.Threshold = 0.45f;
        _config.SileroVad.MinSilenceDuration = 0.6f;
        _config.SileroVad.MinSpeechDuration = 0.15f;
        _config.SileroVad.MaxSpeechDuration = MaxPieceSeconds;
        _config.SileroVad.WindowSize = Window;
        _config.SampleRate = Transcriber.SampleRate;
        _config.NumThreads = 1;
        _config.Provider = "cpu";
        _config.Debug = 0;
    }

    /// <summary>A fresh detector with Dilo's settings, for a live recording.</summary>
    internal VoiceActivityDetector CreateDetector() => new(_config, 120);

    internal const int WindowSize = Window;
    internal const int AirBefore = PadBefore;
    internal const int AirAfter = PadAfter;

    /// <summary>The talking parts of <paramref name="samples"/>, with a little air around each. Empty if nobody spoke.</summary>
    public IReadOnlyList<float[]> Find(float[] samples)
    {
        var ranges = new List<(int Start, int End)>();
        lock (_gate)
        {
            using var vad = new VoiceActivityDetector(_config, 120);
            // Silero needs to hear the end of a recording as silence to close the last piece.
            var padded = new float[samples.Length + Transcriber.SampleRate];
            Array.Copy(samples, padded, samples.Length);
            for (var i = 0; i + Window <= padded.Length; i += Window)
            {
                vad.AcceptWaveform(padded[i..(i + Window)]);
                Drain(vad, ranges, samples.Length);
            }
            vad.Flush();
            Drain(vad, ranges, samples.Length);
        }
        return Merge(ranges, samples.Length).Select(r => samples[r.Start..r.End]).ToList();
    }

    private static void Drain(VoiceActivityDetector vad, List<(int, int)> ranges, int total)
    {
        while (!vad.IsEmpty())
        {
            var seg = vad.Front();
            var start = (int)Math.Min(seg.Start, total);
            var end = (int)Math.Min(seg.Start + seg.Samples.Length, total);
            if (end > start) ranges.Add((start, end));
            vad.Pop();
        }
    }

    /// <summary>Adds air around each piece and joins pieces that then touch, unless that makes one too long.</summary>
    public static IReadOnlyList<(int Start, int End)> Merge(IEnumerable<(int Start, int End)> ranges, int total)
    {
        var max = (int)(MaxPieceSeconds * Transcriber.SampleRate);
        var result = new List<(int Start, int End)>();
        foreach (var (s, e) in ranges.OrderBy(r => r.Start))
        {
            var start = Math.Max(0, s - PadBefore);
            var end = Math.Min(total, e + PadAfter);
            if (result.Count > 0 && start <= result[^1].End && end - result[^1].Start <= max + PadBefore + PadAfter)
                result[^1] = (result[^1].Start, Math.Max(result[^1].End, end));
            else if (result.Count > 0 && start < result[^1].End)
                result.Add((result[^1].End, end));
            else
                result.Add((start, end));
        }
        return result;
    }

    public void Dispose() { }
}
