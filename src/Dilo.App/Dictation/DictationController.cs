using Dilo.App.Platform;
using Dilo.Core.Speech;
using Dilo.Core.Storage;
using Dilo.Core.Text;

namespace Dilo.App.Dictation;

/// <summary>
/// One dictation from start to end: the talk key goes down → the microphone opens and phrases are heard while
/// you talk → the key comes up → the last phrase is heard, the text is tidied and typed where you were writing.
/// </summary>
internal sealed class DictationController
{
    /// <summary>Holding the key for less than this without talking is taken as an accident.</summary>
    private static readonly TimeSpan Tap = TimeSpan.FromMilliseconds(350);
    /// <summary>A dictation stops by itself after this long.</summary>
    private static readonly TimeSpan Longest = TimeSpan.FromMinutes(6);

    private readonly DiloHost _host;
    private readonly Func<DiloSettings, ISoundSource> _makeSource;
    private readonly System.Windows.Threading.DispatcherTimer _limit = new();
    private State _state = State.Idle;
    private ISoundSource? _source;
    private LiveSession? _session;
    private DateTime _downAt;
    private (uint Pid, string? Name, bool Elevated) _target;

    private enum State { Idle, Listening, Writing }

    public bool Idle => _state == State.Idle;
    public string? LastText { get; private set; }
    /// <summary>The last sound source, for CI checks that play a recording.</summary>
    public ISoundSource? LastSource { get; private set; }
    public event Action<Heard>? Typed;

    public DictationController(DiloHost host, Func<DiloSettings, ISoundSource> makeSource)
    {
        _host = host;
        _makeSource = makeSource;
        host.Hook.Down += OnDown;
        host.Hook.Up += () => _ = OnUpAsync();
        host.Hook.Spoiled += () => Cancel();
        host.Hook.Escape += () => Cancel("Cancelled");
        _limit.Interval = Longest;
        _limit.Tick += (_, _) => { _limit.Stop(); _ = OnUpAsync(); };
    }

    private void OnDown()
    {
        var pill = _host.Pill;
        if (_host.Settings.Paused || _state != State.Idle) return;
        if (!_host.Listener.Ready)
        {
            if (_host.Loading is { } loading) pill.Message($"Dilo is getting {loading.Name} ready. One moment.", 2.5);
            else if (_host.Downloads.Count > 0) pill.Message("Dilo's voice engine is still downloading.", 2.5);
            else { pill.Message("Download a voice engine in Dilo to start.", 3); _host.ShowSettings(); }
            return;
        }

        _target = Native.ForegroundApp();
        var session = _host.Listener.Start();
        var source = _makeSource(_host.Settings);
        source.Samples += s => session.Add(s);
        source.Level += pill.SetLevel;
        try { source.Start(); }
        catch (MicrophoneException e)
        {
            source.Dispose();
            session.Dispose();
            pill.Message(e.Message, 6);
            Log.Write("microphone", e);
            return;
        }
        _source = LastSource = source;
        _session = session;
        _state = State.Listening;
        _downAt = DateTime.UtcNow;
        _limit.Start();
        if (_host.Settings.Sounds) Sounds.Start();
        pill.Listening();
    }

    private async Task OnUpAsync()
    {
        if (_state != State.Listening || _session is not { } session) return;
        _limit.Stop();
        _source?.Stop();
        _source?.Dispose();
        _source = null;
        _session = null;
        _state = State.Writing;
        var pill = _host.Pill;

        try
        {
            if (DateTime.UtcNow - _downAt < Tap && !session.HeardSpeech)
            {
                pill.HideNow();
                return;
            }
            if (_host.Settings.Sounds) Sounds.Stop();
            pill.Writing();

            var heard = await session.FinishAsync();
            if (heard.NobodySpoke)
            {
                pill.Message("Didn't catch that", 1.6);
                return;
            }

            var text = TextCleanup.ForTyping(heard.Text, _host.Settings.SpaceAfter);
            // Windows won't let an ordinary app type into one running as administrator (Afina, for one).
            var canType = !_target.Elevated || Native.SelfElevated();
            var outcome = await Typist.TypeAsync(text, _host.Settings.RestoreClipboard, canType);
            LastText = heard.Text;
            if (_host.Settings.KeepHistory)
                _host.History.Add(new global::Dilo.Core.Storage.Dictation(DateTimeOffset.Now, heard.Text, _target.Name, heard.Transcription?.EngineId ?? "",
                    Math.Round(heard.Transcription?.AudioSeconds ?? 0, 1), Math.Round(heard.Transcription?.Took.TotalSeconds ?? 0, 2)));

            if (outcome == Typist.Outcome.CopiedOnly)
                pill.Message("Copied. That app runs as administrator, so press Ctrl + V to paste it.", 5);
            else
                pill.Done();
            Typed?.Invoke(heard);
        }
        catch (Exception e)
        {
            Log.Write("dictation", e);
            pill.Message("Something went wrong. Try again.", 3);
        }
        finally
        {
            session.Dispose();
            _state = State.Idle;
        }
    }

    /// <summary>Drops the dictation in progress (Esc, a Windows shortcut, or quitting).</summary>
    public void Cancel(string? say = null)
    {
        if (_state != State.Listening) return;
        _limit.Stop();
        _source?.Stop();
        _source?.Dispose();
        _source = null;
        _session?.Dispose();
        _session = null;
        _state = State.Idle;
        if (say is null) _host.Pill.HideNow(); else _host.Pill.Message(say, 1);
    }
}
