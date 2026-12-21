using Dilo.Core.Text;
using SherpaOnnx;

namespace Dilo.Core.Speech;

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
            _work = Task.Run(async () =>
            {
                await before.ConfigureAwait(false);
                var t = _transcriber.Transcribe(piece);
                lock (_gate)
                {
                    _engineTime += t.Took;
                    _pieces.AddRange(t.Pieces);
                }
            });
        }
    }

    public void Dispose()
    {
        lock (_gate) { _finished = true; }
        try { _work.Wait(TimeSpan.FromSeconds(30)); } catch (AggregateException) { }
        _vad.Dispose();
    }
}
