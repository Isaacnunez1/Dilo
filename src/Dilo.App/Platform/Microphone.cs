using Dilo.Core.Audio;
using NAudio.Wave;

namespace Dilo.App.Platform;

/// <summary>Something that hears: the real microphone, or a recording played in its place (CI checks).</summary>
internal interface ISoundSource : IDisposable
{
    /// <summary>16 kHz mono samples, as they arrive (on a background thread).</summary>
    event Action<float[]>? Samples;
    /// <summary>How loud it is right now, 0..1, for the bars in the pill.</summary>
    event Action<float>? Level;
    void Start();
    void Stop();
}

/// <summary>Records from a microphone through Windows (16 kHz, mono). It's only open while the talk key is held.</summary>
internal sealed class Microphone : ISoundSource
{
    private readonly string? _device;
    private WaveInEvent? _wave;

    public event Action<float[]>? Samples;
    public event Action<float>? Level;

    public Microphone(string? deviceName) => _device = deviceName;

    /// <summary>The microphones Windows knows, by name (Windows cuts names at 31 letters).</summary>
    public static IReadOnlyList<string> Devices()
    {
        var list = new List<string>();
        for (var i = 0; i < WaveInEvent.DeviceCount; i++)
        {
            try { list.Add(WaveInEvent.GetCapabilities(i).ProductName); } catch (NAudio.MmException) { }
        }
        return list;
    }

    private int DeviceNumber()
    {
        if (string.IsNullOrEmpty(_device)) return -1; // WAVE_MAPPER: Windows' default microphone
        var devices = Devices();
        var i = devices.ToList().FindIndex(d => string.Equals(d, _device, StringComparison.OrdinalIgnoreCase));
        return i; // -1 if it was unplugged: fall back to the default
    }

    public void Start()
    {
        Stop();
        var wave = new WaveInEvent
        {
            DeviceNumber = DeviceNumber(),
            WaveFormat = new WaveFormat(16000, 16, 1),
            BufferMilliseconds = 40,
            NumberOfBuffers = 4,
        };
        wave.DataAvailable += (_, e) =>
        {
            var n = e.BytesRecorded / 2;
            var samples = new float[n];
            double sum = 0;
            for (var i = 0; i < n; i++)
            {
                var s = BitConverter.ToInt16(e.Buffer, i * 2) / 32768f;
                samples[i] = s;
                sum += s * s;
            }
            Samples?.Invoke(samples);
            Level?.Invoke(LevelOf(sum, n));
        };
        try { wave.StartRecording(); }
        catch (NAudio.MmException e)
        {
            wave.Dispose();
            throw new MicrophoneException(e.Result == NAudio.MmResult.BadDeviceId
                ? "Dilo didn't find a microphone. Plug one in, or pick one in Dilo's settings."
                : "Windows didn't let Dilo use the microphone. Check Settings › Privacy & security › Microphone, and let desktop apps use it.", e);
        }
        _wave = wave;
    }

    /// <summary>Loudness on a 0..1 scale that suits speech (about -50 dB to -10 dB).</summary>
    public static float LevelOf(double sumOfSquares, int n)
    {
        if (n == 0) return 0;
        var rms = Math.Sqrt(sumOfSquares / n);
        var db = 20 * Math.Log10(rms + 1e-9);
        return (float)Math.Clamp((db + 50) / 40, 0, 1);
    }

    public void Stop()
    {
        var w = _wave;
        _wave = null;
        if (w is null) return;
        // A device that's gone (USB or Bluetooth pulled out) can refuse both; neither may stop Dilo from carrying on.
        try { w.StopRecording(); } catch (Exception e) { Log.Write("microphone", e.GetType().Name + " on stopping"); }
        try { w.Dispose(); } catch (Exception e) { Log.Write("microphone", e.GetType().Name + " on closing"); }
    }

    public void Dispose() => Stop();
}

internal sealed class MicrophoneException(string message, Exception inner) : Exception(message, inner);

/// <summary>Plays a WAV file as if it were the microphone, at real speed or faster. Used by CI's end-to-end check.</summary>
internal sealed class RecordingSource(string wavPath, double speed = 1) : ISoundSource
{
    private CancellationTokenSource? _cts;
    public event Action<float[]>? Samples;
    public event Action<float>? Level;
    public Task Finished { get; private set; } = Task.CompletedTask;

    public void Start()
    {
        var samples = Wav.Read16k(wavPath);
        var cts = _cts = new CancellationTokenSource();
        Finished = Task.Run(async () =>
        {
            const int chunk = 640; // 40 ms
            for (var i = 0; i < samples.Length && !cts.IsCancellationRequested; i += chunk)
            {
                var part = samples.AsSpan(i, Math.Min(chunk, samples.Length - i)).ToArray();
                Samples?.Invoke(part);
                Level?.Invoke(Microphone.LevelOf(part.Sum(s => (double)s * s), part.Length));
                await Task.Delay(TimeSpan.FromMilliseconds(40 / speed));
            }
        });
    }

    public void Stop() => _cts?.Cancel();
    public void Dispose() => Stop();
}
