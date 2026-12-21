using System.Diagnostics;
using SherpaOnnx;

namespace Dilo.Core.Speech;

/// <summary>One loaded speech engine. Loading takes a few seconds, so Dilo keeps it in memory and reuses it.</summary>
public sealed class Transcriber : IDisposable
{
    public const int SampleRate = 16000;

    private readonly OfflineRecognizer _recognizer;
    private readonly object _gate = new();
    private bool _disposed;

    public EngineInfo Engine { get; }

    private Transcriber(EngineInfo engine, OfflineRecognizer recognizer)
    {
        Engine = engine;
        _recognizer = recognizer;
    }

    /// <summary>Loads <paramref name="engine"/> from <paramref name="folder"/>, where its files were unpacked.</summary>
    public static Transcriber Load(EngineInfo engine, string folder, int? threads = null)
    {
        foreach (var f in engine.Files)
            if (!File.Exists(Path.Combine(folder, f)))
                throw new FileNotFoundException($"{engine.Name} is missing {f}. Download it again in Dilo's settings.", Path.Combine(folder, f));

        string P(string name) => Path.Combine(folder, name);
        var config = new OfflineRecognizerConfig();
        config.FeatConfig.SampleRate = SampleRate;
        config.FeatConfig.FeatureDim = engine.Kind == EngineKind.NemoTransducer ? 128 : 80;
        config.ModelConfig.NumThreads = threads ?? DefaultThreads();
        config.ModelConfig.Provider = "cpu";
        config.ModelConfig.Debug = 0;
        config.DecodingMethod = "greedy_search";

        switch (engine.Kind)
        {
            case EngineKind.NemoTransducer:
                config.ModelConfig.Transducer.Encoder = P(engine.Files[0]);
                config.ModelConfig.Transducer.Decoder = P(engine.Files[1]);
                config.ModelConfig.Transducer.Joiner = P(engine.Files[2]);
                config.ModelConfig.Tokens = P(engine.Files[3]);
                config.ModelConfig.ModelType = "nemo_transducer";
                break;
            case EngineKind.Whisper:
                config.ModelConfig.Whisper.Encoder = P(engine.Files[0]);
                config.ModelConfig.Whisper.Decoder = P(engine.Files[1]);
                config.ModelConfig.Whisper.Language = "en";
                config.ModelConfig.Whisper.Task = "transcribe";
                config.ModelConfig.Whisper.TailPaddings = -1;
                config.ModelConfig.Tokens = P(engine.Files[2]);
                break;
        }
        return new Transcriber(engine, new OfflineRecognizer(config));
    }

    /// <summary>Half the cores, between 2 and 8: fast, without freezing whatever the person is doing.</summary>
    public static int DefaultThreads() => Math.Clamp(Environment.ProcessorCount / 2, 2, 8);

    /// <summary>Turns speech pieces (16 kHz mono) into text, one piece at a time, joined with spaces.</summary>
    public Transcription Transcribe(IReadOnlyList<float[]> pieces)
    {
        var watch = Stopwatch.StartNew();
        var parts = new List<string>();
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            foreach (var piece in pieces)
            {
                if (piece.Length == 0) continue;
                using var stream = _recognizer.CreateStream();
                stream.AcceptWaveform(SampleRate, piece);
                _recognizer.Decode(stream);
                var text = stream.Result.Text?.Trim();
                if (!string.IsNullOrEmpty(text)) parts.Add(text);
            }
        }
        var seconds = pieces.Sum(p => p.Length) / (double)SampleRate;
        return new Transcription(parts, watch.Elapsed, seconds, Engine.Id);
    }

    public Transcription Transcribe(float[] samples) => Transcribe([samples]);

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _recognizer.Dispose();
        }
    }
}

/// <summary>What the engine heard, piece by piece, and how long it took.</summary>
public sealed record Transcription(IReadOnlyList<string> Pieces, TimeSpan Took, double AudioSeconds, string EngineId)
{
    public string RawText => string.Join(" ", Pieces);
}
