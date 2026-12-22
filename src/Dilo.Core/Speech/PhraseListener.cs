using Dilo.Core.Text;
using SherpaOnnx;

namespace Dilo.Core.Speech;

/// <summary>
/// Hands-free listening: sound goes in for as long as it's on, and each phrase comes out as text when the person
/// pauses. Nothing is kept: once a phrase is written, its sound is gone.
/// </summary>
public sealed class PhraseListener : IDisposable
{
    private readonly Func<float[], Heard> _hear;
    private readonly VoiceActivityDetector _vad;
    private readonly float[] _window = new float[SpeechFinder.WindowSize];
    private readonly List<float> _recent = new(Transcriber.SampleRate * 30);
    private long _recentStart; // where _recent begins, in samples since the start
    private int _fill;
    private Task _work = Task.CompletedTask;
    private bool _stopped;
    private readonly object _gate = new();

    /// <summary>A phrase was heard. Raised in order, on a background thread.</summary>
    public event Action<Heard>? Phrase;
    /// <summary>Someone started or stopped talking (on the microphone's thread): the first sign that Dilo hears them.</summary>
    public event Action<bool>? Talking;
    private bool _talking;

    internal PhraseListener(SpeechFinder finder, Func<float[], Heard> hear)
    {
        _vad = finder.CreateDetector();
        _hear = hear;
    }

    public void Add(ReadOnlySpan<float> samples)
    {
        lock (_gate)
        {
            if (_stopped) return;
            foreach (var s in samples)
            {
                _recent.Add(s);
                _window[_fill++] = s;
                if (_fill < _window.Length) continue;
                _fill = 0;
                _vad.AcceptWaveform(_window.ToArray());
                if (_vad.IsSpeechDetected() != _talking) Talking?.Invoke(_talking = !_talking);
                Drain();
            }
            // Enough for the longest phrase and the air around it.
            var most = (int)(SpeechFinder.MaxPieceSeconds + 5) * Transcriber.SampleRate;
            if (_recent.Count > most + Transcriber.SampleRate * 5)
            {
                _recentStart += _recent.Count - most;
                _recent.RemoveRange(0, _recent.Count - most);
            }
        }
    }

    private void Drain()
    {
        while (!_vad.IsEmpty())
        {
            var seg = _vad.Front();
            var start = (int)Math.Clamp(seg.Start - SpeechFinder.AirBefore - _recentStart, 0, _recent.Count);
            var end = (int)Math.Clamp(seg.Start + seg.Samples.Length + SpeechFinder.AirAfter - _recentStart, start, _recent.Count);
            _vad.Pop();
            if (end <= start) continue;
            var sound = _recent.GetRange(start, end - start).ToArray();
            var before = _work;
            _work = Task.Run(async () =>
            {
                await before.ConfigureAwait(false);
                if (_stopped) return;
                try
                {
                    var heard = _hear(sound);
                    if (heard.Text.Length > 0 && !_stopped) Phrase?.Invoke(heard);
                }
                // Whatever went wrong with one phrase (the engine was just changed, or it choked on this sound), the next one is still heard.
                catch (Exception) { }
            });
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_stopped) return;
            _stopped = true;
            _vad.Dispose();
        }
    }
}
