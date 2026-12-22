using System.Text.RegularExpressions;
using System.Windows;
using Dilo.App.Platform;
using Dilo.Core.Speech;
using Dilo.Core.Text;

namespace Dilo.App.Dictation;

/// <summary>
/// Hands-free: the microphone stays on and each phrase that's a command is carried out, with no key held. Anything
/// else said in the room is dropped, on this PC. Words are only typed after "type …" or "start typing".
/// The pill shows it for as long as it's on.
/// </summary>
internal sealed partial class HandsFree(DiloHost host, Func<Dilo.Core.Storage.DiloSettings, ISoundSource> makeSource) : IDisposable
{
    private ISoundSource? _source;
    private PhraseListener? _phrases;
    private readonly SemaphoreSlim _one = new(1, 1);
    private bool _typing, _asleep;
    private DateTime _typedAt = DateTime.MinValue;
    /// <summary>When a command was last carried out: for a while after, the person is plainly talking to Dilo.</summary>
    private DateTime _commandAt = DateTime.MinValue;
    /// <summary>When the microphone last gave sound (it does every 40 ms, silence included), to notice one that went away.</summary>
    private long _soundAt;
    private System.Windows.Threading.DispatcherTimer? _watch;

    public bool On => _source is not null;
    public ISoundSource? Source => _source;
    /// <summary>What was heard and whether it was acted on (for CI checks).</summary>
    public event Action<string, bool>? Handled;

    /// <summary>Starts or stops to match the settings, the engine and pause.</summary>
    public void Refresh(bool restart = false)
    {
        var want = host.Settings is { HandsFree: true, Paused: false } && host.Listener.Ready;
        if (On && (!want || restart)) Stop();
        if (want && !On) Start();
        ShowResting();
    }

    private void Start()
    {
        _typing = _asleep = false;
        var phrases = host.Listener.Phrases();
        phrases.Phrase += heard => Application.Current?.Dispatcher.BeginInvoke(() => _ = OnPhraseAsync(phrases, heard));
        var source = makeSource(host.Settings);
        source.Samples += s =>
        {
            Volatile.Write(ref _soundAt, Environment.TickCount64);
            // While the talk key is held, that dictation has the voice.
            if (!host.Dictation.Listening) phrases.Add(s);
        };
        try { source.Start(); }
        catch (MicrophoneException e)
        {
            source.Dispose();
            phrases.Dispose();
            host.Settings.HandsFree = false;
            host.SaveSettings();
            host.Pill.Message(e.Message, 6);
            Log.Write("hands-free", e);
            return;
        }
        _source = source;
        _phrases = phrases;
        Volatile.Write(ref _soundAt, Environment.TickCount64);
        if (_watch is null)
        {
            // An unplugged headset, or a PC back from sleep: Windows stops sending sound without a word. Open it again.
            _watch = new() { Interval = TimeSpan.FromSeconds(5) };
            _watch.Tick += (_, _) =>
            {
                if (!On || Environment.TickCount64 - Volatile.Read(ref _soundAt) < 5000) return;
                Log.Write("hands-free", "the microphone went quiet; opening it again");
                Refresh(restart: true);
            };
        }
        _watch.Start();
    }

    private void Stop()
    {
        _watch?.Stop();
        _source?.Stop();
        _source?.Dispose();
        _source = null;
        _phrases?.Dispose();
        _phrases = null;
    }

    private void ShowResting() => host.Pill.Rest(!On ? null : _asleep ? "Asleep. Say “wake up”." : _typing ? "Typing. Say “stop typing”." : "Hands-free");

    private async Task OnPhraseAsync(PhraseListener from, Heard heard)
    {
        await _one.WaitAsync();
        try
        {
            // The talk key has the floor until its words are typed: "press enter" said right after letting go comes after them.
            for (var i = 0; i < 600 && host.Dictation.TalkKeyBusy && !host.Dictation.Listening; i++) await Task.Delay(50);
            if (!ReferenceEquals(from, _phrases) || host.Dictation.TalkKeyBusy) return;
            var acted = await ActAsync(heard);
            Handled?.Invoke(heard.Text, acted);
        }
        catch (Exception e) { Log.Write("hands-free", e); }
        finally { _one.Release(); }
    }

    private async Task<bool> ActAsync(Heard heard)
    {
        var command = Commands.Parse(heard.Text, host.Settings.Words, host.Navigator.MarksShown, handsFree: true);
        var go = command.Go;
        if (_asleep)
        {
            if (go?.Kind != NavKind.Wake) return false;
            _asleep = false;
            ShowResting();
            host.Pill.Message("Listening", 1.2);
            return true;
        }
        switch (go?.Kind)
        {
            case NavKind.Sleep: _asleep = true; _typing = false; host.Navigator.HideMarks(); ShowResting(); return true;
            case NavKind.StopTyping: _typing = false; _typedAt = DateTime.MinValue; ShowResting(); return true;
            case NavKind.StartTyping: _typing = true; ShowResting(); return true;
            case NavKind.HandsFreeOff: host.SetHandsFree(false); return true;
            case NavKind.Wake or NavKind.HandsFreeOn: return true;
        }

        // Several steps in one breath ("go to Claude, to the QoreBit chat and type hello"): each in turn.
        if (!_typing && CommandSteps.Split(heard.Text) is { Count: > 1 } steps
            && steps.All(s => Commands.Parse(s, host.Settings.Words, host.Navigator.MarksShown, handsFree: true).Kind != CommandKind.None))
        {
            var did = await host.Dictation.CommandAsync(heard.Text);
            if (did) _commandAt = DateTime.UtcNow;
            _typedAt = steps[^1].StartsWith("Type ", StringComparison.Ordinal) ? DateTime.UtcNow : _typedAt;
            return did;
        }

        // A pause in the middle of "type …" doesn't end it: what follows right away still belongs to it.
        var began = DateTime.UtcNow - TimeSpan.FromSeconds((heard.Transcription?.AudioSeconds ?? 0) + 0.6);
        var goingOn = began - _typedAt < TimeSpan.FromSeconds(3);
        if (go is { Kind: NavKind.Type })
        {
            await host.Dictation.WriteAsync(go.Target, go.ThenEnter);
            _typedAt = go.ThenEnter ? DateTime.MinValue : DateTime.UtcNow;
            return true;
        }
        // One stray word from the room ("Back.", "Cut.", "Undo.") mustn't lose a web form or the last sentence: on its own
        // it only counts while numbers are up, or soon after another command or some typing. "Go back" always counts.
        var attending = host.Navigator.MarksShown || DateTime.UtcNow - _commandAt < TimeSpan.FromSeconds(30) || DateTime.UtcNow - _typedAt < TimeSpan.FromSeconds(30);
        var bare = heard.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length == 1;
        var risky = go is { Kind: NavKind.Keys, Target: "back" or "forward" or "cut" or "pasted" or "backspace" or "refresh" or "escape" or "redo" }
            || go is null && command.Kind is CommandKind.Undo or CommandKind.Tab or CommandKind.ScratchThat;
        if (bare && risky && !attending && !_typing) return false;
        if (go is not null && !_typing)
        {
            var did = await host.Dictation.RunHandsFreeAsync(command, heard.Text);
            if (did) _commandAt = DateTime.UtcNow;
            return did;
        }
        if (_typing || goingOn && command.Kind == CommandKind.None)
        {
            // As with the talk key: commands are carried out, the rest is typed.
            await host.Dictation.WriteAsync(heard.Text, enter: false, commandsToo: true);
            if (!_typing) _typedAt = DateTime.UtcNow;
            return true;
        }

        // Talk in the room mustn't send, clear or rewrite anything, so sound-alikes of "enter" only count right after typing.
        var justTyped = DateTime.UtcNow - _typedAt < TimeSpan.FromSeconds(20);
        var allowed = command.Kind switch
        {
            CommandKind.Enter => justTyped || PlainEnter().IsMatch(heard.Text),
            CommandKind.Tab or CommandKind.Undo or CommandKind.ScratchThat or CommandKind.Delete => true,
            CommandKind.Mark or CommandKind.ClearAll or CommandKind.Rewrite => justTyped,
            _ => false,
        };
        if (allowed)
        {
            if (command.Kind == CommandKind.Enter) _typedAt = DateTime.MinValue;
            var did = await host.Dictation.RunHandsFreeAsync(command, command.Kind == CommandKind.Delete ? heard.Text : null);
            if (did) _commandAt = DateTime.UtcNow;
            return did;
        }
        // Said to Dilo by name, in other words: the AI works out what's meant.
        if (ByName().IsMatch(heard.Text)) return await host.Dictation.AskAsync(ByName().Replace(heard.Text, ""));
        return false;
    }

    public void Dispose() => Stop();

    [GeneratedRegex(@"^\W*(?:(?:press|hit) )?(?:the )?enter(?: key)?\W*$|^\W*send(?: it| the message)?\W*$", RegexOptions.IgnoreCase)] private static partial Regex PlainEnter();
    [GeneratedRegex(@"^\W*(?:(?:hey|okay|ok)[\s,]+)?dilo\b[\s,.!]*", RegexOptions.IgnoreCase)] private static partial Regex ByName();
}
