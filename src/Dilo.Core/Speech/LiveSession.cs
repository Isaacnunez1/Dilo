using Dilo.Core.Text;
using SherpaOnnx;

namespace Dilo.Core.Speech;

/// <summary>The words so far while someone talks: finished phrases, and a first guess at the one still going.</summary>
public sealed record LiveText(string Done, string Partial)
{
    public string All => Partial.Length == 0 ? Done : Done.Length == 0 ? Partial : Done + " " + Partial;
}

/// <summary>
/// One dictation while it's happening. Sound goes in as it's recorded; each time the person pauses, the phrase
/// just finished is turned into text in the background. When they let go, only the last phrase is left to do,
/// so the text arrives about as fast for a long dictation as for a short one.
/// </summary>
public sealed class LiveSession : IDisposable
{
    private readonly Listener _listener;
    private readonly Transcriber _transcriber;
    private readonly VoiceActivityDetector _vad;
    private readonly List<float> _all = new(16000 * 30);
    private readonly List<string> _pieces = [];
    private readonly float[] _window = new float[SpeechFinder.WindowSize];
    private int _windowFill;
    private int _lastEnd;
    private double _speechSeconds;
    private Task _work = Task.CompletedTask;
    private readonly object _gate = new();
    private readonly DateTime _started = DateTime.UtcNow;
    private TimeSpan _engineTime;
    private bool _finished;
    private Task _peek = Task.CompletedTask;
    private string _partial = "";
    private volatile bool _dropped; // disposed: phrases still queued aren't worth the engine's time
    private int _closed; // phrases closed so far; a guess made before the latest one closed is stale

    internal LiveSession(Listener listener, SpeechFinder finder, Transcriber transcriber)
    {
        _listener = listener;
        _transcriber = transcriber;
        _vad = finder.CreateDetector();
    }

    /// <summary>Seconds recorded so far.</summary>
    public double Seconds { get { lock (_gate) return _all.Count / (double)Transcriber.SampleRate; } }

    /// <summary>True once anyone has been heard talking.</summary>
    public bool HeardSpeech { get; private set; }

    /// <summary>
    /// The words so far changed: a phrase was finished, or a guess at the one still going was made. Raised on a
    /// background thread.
    /// </summary>
    public event Action<LiveText>? Progress;

    /// <summary>The words so far.</summary>
    public LiveText Words { get { lock (_gate) return new LiveText(TextCleanup.Clean(_pieces), _partial); } }

    /// <summary>The longest stretch of an unfinished phrase that's guessed at (the end of it).</summary>
    public const double PeekSeconds = 10;

    /// <summary>Phrases the engine couldn't turn into words.</summary>
    public int Failed { get; private set; }

    /// <summary>
    /// Guesses at the phrase still being spoken, for showing words live. Does nothing if the engine is busy, so
    /// it can be called often (every half second or so); finished phrases always come first.
    /// </summary>
    public void Peek()
    {
        lock (_gate)
        {
            if (_finished || !_work.IsCompleted || !_peek.IsCompleted || !HeardSpeech) return;
            var start = Math.Max(_lastEnd, _all.Count - (int)(PeekSeconds * Transcriber.SampleRate));
            if (_all.Count - start < Transcriber.SampleRate / 2) return;
            if (!_vad.IsSpeechDetected()) return; // between phrases: nothing open to guess at
            var open = _all.GetRange(start, _all.Count - start).ToArray();
            var closed = _closed;
            _peek = Task.Run(() =>
            {
                Transcription t;
                try { t = _transcriber.Transcribe(open); }
                catch (Exception) { return; } // only a guess at words still being said: the phrase itself comes later
                lock (_gate)
                {
                    if (closed != _closed || _finished) return;
                    _partial = TextCleanup.Clean(t.Pieces);
                }
                Raise();
            });
        }
    }

    private void Raise()
    {
        var handler = Progress;
        if (handler is null) return;
        LiveText words;
        lock (_gate) words = new LiveText(TextCleanup.Clean(_pieces), _partial);
        try { handler(words); } catch (Exception) { /* a display problem never stops the dictation */ }
    }

    /// <summary>Adds recorded sound (16 kHz mono, -1..1).</summary>
    public void Add(ReadOnlySpan<float> samples)
    {
        lock (_gate)
        {
            if (_finished) return;
            foreach (var s in samples)
            {
                _all.Add(s);
                _window[_windowFill++] = s;
                if (_windowFill == _window.Length)
                {
                    _vad.AcceptWaveform(_window.ToArray());
                    _windowFill = 0;
                    if (_vad.IsSpeechDetected()) HeardSpeech = true;
                    Drain();
                }
            }
        }
    }

    /// <summary>Ends the recording and returns everything that was said.</summary>
    public async Task<Heard> FinishAsync()
    {
        Task work;
        lock (_gate)
        {
            if (!_finished)
            {
                _finished = true;
                // A second of silence lets the detector close the last phrase.
                var tail = new float[SpeechFinder.WindowSize];
                for (var i = 0; i < Transcriber.SampleRate / tail.Length + 1; i++) _vad.AcceptWaveform(tail);
                _vad.Flush();
                Drain();
            }
            work = _work;
        }
        await work.ConfigureAwait(false);
        await _peek.ConfigureAwait(false);
        lock (_gate)
        {
            var text = TextCleanup.Clean(_pieces);
            if (text.Length == 0) return Heard.Nothing;
            return new Heard(text, new Transcription(_pieces.ToList(), _engineTime, _speechSeconds, _transcriber.Engine.Id), false);
        }
    }

    /// <summary>Takes finished phrases from the detector and queues them for the engine, in order.</summary>
    private void Drain()
    {
        while (!_vad.IsEmpty())
        {
            var seg = _vad.Front();
            var start = (int)Math.Max(Math.Max(0, seg.Start - SpeechFinder.AirBefore), _lastEnd);
            var end = (int)Math.Min(_all.Count, seg.Start + seg.Samples.Length + SpeechFinder.AirAfter);
            _vad.Pop();
            if (end <= start) continue;
            _lastEnd = end;
            HeardSpeech = true;
            var piece = _all.GetRange(start, end - start).ToArray();
            _speechSeconds += piece.Length / (double)Transcriber.SampleRate;
            var before = _work;
            var peek = _peek;
            _closed++;
            _work = Task.Run(async () =>
            {
                await before.ConfigureAwait(false);
                await peek.ConfigureAwait(false); // the engine does one thing at a time
                if (_dropped) return;
                Transcription t;
                // One phrase the engine chokes on (or an engine swapped out under it) loses that phrase, not the whole dictation.
                try { t = _transcriber.Transcribe(piece); }
                catch (Exception) { Failed++; return; }
                lock (_gate)
                {
                    _engineTime += t.Took;
                    _pieces.AddRange(t.Pieces);
                    _partial = "";
                }
                if (!_finished) Raise();
            });
        }
    }

    public void Dispose()
    {
        Task work, peek;
        lock (_gate)
        {
            if (_dropped) return;
            _dropped = _finished = true;
            work = _work;
            peek = _peek;
        }
        // Never waited for here: this is called on the thread that also answers Windows' keyboard hook.
        Task.WhenAll(work, peek).ContinueWith(t => { _ = t.Exception; _vad.Dispose(); }, TaskScheduler.Default);
    }
}
