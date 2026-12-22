using Dilo.Core.Text;

namespace Dilo.Core.Speech;

/// <summary>What one dictation became.</summary>
public sealed record Heard(string Text, Transcription? Transcription, bool NobodySpoke)
{
    public static Heard Nothing { get; } = new("", null, true);
}

/// <summary>
/// The whole local path from a recording to text: find the talking, run the engine, tidy the words.
/// Holds one loaded engine; swapping engines loads the new one before letting the old one go.
/// </summary>
public sealed class Listener : IDisposable
{
    private readonly SpeechFinder _finder;
    private Transcriber? _transcriber;
    private readonly object _gate = new();

    public Listener(string sileroModelPath) => _finder = new SpeechFinder(sileroModelPath);

    public EngineInfo? Engine { get { lock (_gate) return _transcriber?.Engine; } }
    public bool Ready { get { lock (_gate) return _transcriber is not null; } }

    /// <summary>Loads an engine (slow: seconds) and switches to it.</summary>
    public void Use(EngineInfo engine, string folder)
    {
        var next = Transcriber.Load(engine, folder);
        Transcriber? old;
        lock (_gate) { old = _transcriber; _transcriber = next; }
        old?.Dispose();
    }

    /// <summary>Starts a live dictation with the loaded engine.</summary>
    public LiveSession Start()
    {
        Transcriber t;
        lock (_gate) t = _transcriber ?? throw new InvalidOperationException("No speech engine is loaded yet.");
        return new LiveSession(this, _finder, t);
    }

    /// <summary>Starts hands-free listening: a phrase at a time, for as long as it's kept.</summary>
    public PhraseListener Phrases() => new(_finder, sound =>
    {
        Transcriber t;
        lock (_gate) t = _transcriber ?? throw new InvalidOperationException("No speech engine is loaded yet.");
        var transcription = t.Transcribe(sound);
        var text = TextCleanup.Clean(transcription.Pieces);
        return new Heard(text, transcription, text.Length == 0);
    });

    public Heard Hear(float[] samples) => Hear(samples, null);

    /// <summary>Text for a 16 kHz mono recording. Uses <paramref name="other"/> instead of the loaded engine when given.</summary>
    public Heard Hear(float[] samples, Transcriber? other)
    {
        var pieces = _finder.Find(samples);
        if (pieces.Count == 0) return Heard.Nothing;
        Transcriber t;
        lock (_gate) t = other ?? _transcriber ?? throw new InvalidOperationException("No speech engine is loaded yet.");
        var transcription = t.Transcribe(pieces);
        var text = TextCleanup.Clean(transcription.Pieces);
        return new Heard(text, transcription, text.Length == 0);
    }

    public void Dispose()
    {
        lock (_gate) { _transcriber?.Dispose(); _transcriber = null; }
        _finder.Dispose();
    }
}
