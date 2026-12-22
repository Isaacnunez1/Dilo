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
    /// <summary>A phrase that wasn't a command by itself: with a pause in the middle, the next one may complete it.</summary>
    private (string Text, DateTime At)? _held;
    /// <summary>What the pill says for a moment about the last phrase, so it's plain that Dilo hears and what it heard.</summary>
    private string? _note;
    private System.Windows.Threading.DispatcherTimer? _noteOff;
    private bool _talking, _tried, _again;
    private long _startedAt;

    public bool On => _source is not null;
    public ISoundSource? Source => _source;
    /// <summary>What was heard and whether it was acted on (for CI checks).</summary>
    public event Action<string, bool>? Handled;

    /// <summary>Starts or stops to match the settings, the engine and pause.</summary>
    public void Refresh(bool restart = false)
    {
        var want = host.Settings is { HandsFree: true, Paused: false } && host.Listener.Ready;
        if (!want) _retrying = false;
        if (On && (!want || restart)) Stop();
        if (want && !On) Start();
        ShowResting();
    }

    private void Start()
    {
        var reopening = _again;
        if (!_again) _typing = _asleep = false;
        _again = _talking = false;
        _startedAt = Environment.TickCount64;
        _held = null;
        _note = null;
        var phrases = host.Listener.Phrases();
        phrases.Phrase += heard => Application.Current?.Dispatcher.BeginInvoke(() => _ = OnPhraseAsync(phrases, heard));
        phrases.Talking += talking => Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (!ReferenceEquals(phrases, _phrases)) return;
            _talking = talking;
            ShowResting();
        });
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
            if (reopening)
            {
                // The microphone isn't back yet (a headset being plugged in, a PC just out of sleep): hands-free stays
                // on and Dilo keeps trying, rather than switching itself off without a word.
                if (!_retrying) host.Pill.Message("Dilo can't hear the microphone right now. It'll keep trying. " + e.Message, 6);
                _retrying = true;
                _watch?.Start();
                Log.Write("hands-free", "the microphone isn't back yet; trying again");
                return;
            }
            host.Settings.HandsFree = false;
            host.SaveSettings();
            host.Pill.Message(e.Message, 6);
            Log.Write("hands-free", e);
            return;
        }
        _source = source;
        _phrases = phrases;
        _retrying = false;
        Volatile.Write(ref _soundAt, Environment.TickCount64);
        if (_watch is null)
        {
            // An unplugged headset, or a PC back from sleep: Windows stops sending sound without a word. Open it again.
            _watch = new() { Interval = TimeSpan.FromSeconds(5) };
            _watch.Tick += (_, _) =>
            {
                if (!On)
                {
                    if (_retrying) { _again = true; Refresh(); }
                    return;
                }
                if (Environment.TickCount64 - Volatile.Read(ref _soundAt) < 5000)
                {
                    // Left on for days, the detector's count of samples would run out: start it afresh in a quiet moment.
                    if (Environment.TickCount64 - _startedAt < 4 * 3600_000L || _talking || _one.CurrentCount == 0 || host.Dictation.TalkKeyBusy) return;
                    Log.Write("hands-free", "a fresh start after four hours");
                    _again = true;
                    Refresh(restart: true);
                    return;
                }
                Log.Write("hands-free", "the microphone went quiet; opening it again");
                _again = true;
                Refresh(restart: true);
            };
        }
        _watch.Start();
    }

    private bool _retrying;

    private void Stop()
    {
        _watch?.Stop();
        _source?.Stop();
        _source?.Dispose();
        _source = null;
        _phrases?.Dispose();
        _phrases = null;
    }

    private void ShowResting() => host.Pill.Rest(!On ? null
        : _asleep ? "Asleep. Say “wake up”."
        : _note ?? (_typing ? "Typing. Say “stop typing”." : "Hands-free") + (_talking && !host.Dictation.Listening ? " · hearing you…" : ""));

    /// <summary>Says in the pill, for a moment, what was heard and what became of it.</summary>
    private void Note(string text, double seconds)
    {
        _note = text;
        if (_noteOff is null)
        {
            _noteOff = new();
            _noteOff.Tick += (_, _) => { _noteOff.Stop(); _note = null; ShowResting(); };
        }
        _noteOff.Stop();
        _noteOff.Interval = TimeSpan.FromSeconds(seconds);
        _noteOff.Start();
        ShowResting();
    }

    /// <summary>Numbers are up, or a command or some typing was a moment ago: Dilo is being talked to.</summary>
    private bool Attending => host.Navigator.MarksShown || DateTime.UtcNow - _commandAt < TimeSpan.FromSeconds(30) || DateTime.UtcNow - _typedAt < TimeSpan.FromSeconds(30);

    /// <summary>
    /// Nobody is plainly talking to Dilo: what the open microphone hears may be a colleague, a phone call or a video.
    /// Then only a plain order counts ("scroll down", "go to Chrome"); "close enough" and "open the door for him" don't.
    /// </summary>
    private bool Cold => _asleep || !Attending && !_typing;

    private bool IsCommand(string text) => CommandSteps.Split(text, openMic: Cold, host.Settings.Words) is { Count: > 0 } steps
        && steps.All(s => Commands.Parse(s, host.Settings.Words, host.Navigator.MarksShown, handsFree: true, switcher: host.Navigator.SwitcherOpen, again: host.Dictation.Repeatable).Kind != CommandKind.None);

    /// <summary>
    /// "Go to cloud", as the speech engine writes "go to Claude": not capitalised, so by its words alone it could be talk.
    /// But it names an app that's open, or a site Dilo knows: common sense says it's for Dilo. Going there loses nothing.
    /// </summary>
    private VoiceCommand KnownPlace(string text)
    {
        var loose = Commands.Parse(text, host.Settings.Words, host.Navigator.MarksShown, handsFree: true, switcher: host.Navigator.SwitcherOpen, again: host.Dictation.Repeatable);
        if (loose.Go is not { Kind: NavKind.Go, New: null, ThenType: null } go || go.Target.Split(' ').Length > 3) return VoiceCommand.None;
        if (!GoesThere().IsMatch(text)) return VoiceCommand.None;
        var open = Desk.Find(go.Target, Desk.Windows(), byAppOnly: true, near: false) is not null;
        return open || Desk.KnownSite(go.Target) is not null ? loose : VoiceCommand.None;
    }
    private bool _waits;

    /// <summary>A phrase as if it had just been heard (for CI checks).</summary>
    internal Task HearAsync(string text) => _phrases is { } p ? OnPhraseAsync(p, new Heard(text, null, false)) : Task.CompletedTask;

    private async Task OnPhraseAsync(PhraseListener from, Heard heard)
    {
        await _one.WaitAsync();
        try
        {
            // The talk key has the floor until its words are typed: "press enter" said right after letting go comes after them.
            for (var i = 0; i < 600 && host.Dictation.TalkKeyBusy && !host.Dictation.Listening; i++) await Task.Delay(50);
            if (!ReferenceEquals(from, _phrases) || host.Dictation.TalkKeyBusy) return;
            // Said with a pause in the middle ("Delete from." … "the highlighted word to the end."): the two halves are one command.
            var began = DateTime.UtcNow - TimeSpan.FromSeconds((heard.Transcription?.AudioSeconds ?? 0) + 0.6);
            var earlier = _held is { } h && began - h.At < TimeSpan.FromSeconds(4) ? h.Text + " " + heard.Text : null;
            // A first half that stops on a word that needs more ("Go to.", "Move it to the.") takes the second with it even
            // when the second could stand alone: "Another window." after "Go to." is where to go, not a new window.
            if (earlier is not null && !_asleep && !_typing && IsCommand(earlier) && (!IsCommand(heard.Text) || Dangles(_held!.Value.Text))) heard = heard with { Text = earlier };
            _tried = false;
            _waits = false;
            var wasAsleep = _asleep;
            var acted = await ActAsync(heard);
            _held = acted || _tried || _asleep ? null : ((earlier ?? heard.Text) is { Length: <= 160 } keep ? keep : heard.Text, DateTime.UtcNow);
            // Nothing of what's said is kept or logged, only that something was heard.
            Log.Write("hands-free", $"a phrase of {heard.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length} words: {(acted ? "done" : _tried ? "tried" : "not a command")}");
            if (On && !wasAsleep && !_asleep)
            {
                // All of it, up to a couple of lines: the person reads here what Dilo made of their words.
                var words = heard.Text.Length > 140 ? heard.Text[..138].TrimEnd() + "…" : heard.Text;
                // Something Dilo would do if it were sure it was meant: how to say so.
                var note = acted ? $"✓ “{words}”" : _tried ? $"Heard “{words}”" : _waits ? $"For Dilo? Say “Dilo” first: “{words}”" : $"Not a command: “{words}”";
                Note(note, Views.Pill.TimeToRead(note, acted ? 3 : 4.5));
            }
            Handled?.Invoke(heard.Text, acted);
        }
        catch (Exception e) { Log.Write("hands-free", e); }
        finally { _one.Release(); }
    }

    private static bool Dangles(string text) =>
        text.TrimEnd(' ', '.', ',', '?', '!', '…').Split(' ') is { Length: <= 8 } words
        && words[^1].ToLowerInvariant() is "to" or "the" or "a" or "an" or "my" or "from" or "of" or "in" or "on" or "onto" or "into" or "with" or "and" or "for" or "at" or "open" or "click" or "press";

    private async Task<bool> ActAsync(Heard heard)
    {
        var cold = Cold;
        var byName = Commands.SaidToDilo(heard.Text);
        var command = Commands.Parse(heard.Text, host.Settings.Words, host.Navigator.MarksShown, handsFree: true, switcher: host.Navigator.SwitcherOpen, again: host.Dictation.Repeatable, openMic: cold);
        if (cold && !_asleep && command.Kind == CommandKind.None) command = KnownPlace(heard.Text);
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

        if (!_typing && HelpCard.Asked(heard.Text, handsFree: true))
        {
            host.ShowHelp();
            _commandAt = DateTime.UtcNow;
            return true;
        }
        if (!_typing && BackAsk.Parse(heard.Text) != BackKind.None)
        {
            _tried = true;
            var did = await host.Dictation.CommandAsync(heard.Text);
            if (did) _commandAt = DateTime.UtcNow;
            return did;
        }
        // "Tell Claude to …": a message for the chat the send key writes to.
        if (!_typing && host.Settings.SendKey && CommandSteps.Tell(heard.Text, host.Settings.SendTo) is not null)
        {
            _tried = true;
            var did = await host.Dictation.CommandAsync(heard.Text);
            if (did) _commandAt = DateTime.UtcNow;
            return did;
        }
        // Several steps in one breath ("go to Claude, to the QoreBit chat and type hello"): each in turn.
        if (!_typing && CommandSteps.Split(heard.Text, openMic: cold, host.Settings.Words) is { Count: > 1 } steps
            && steps.All(s => Commands.Parse(s, host.Settings.Words, host.Navigator.MarksShown, handsFree: true, switcher: host.Navigator.SwitcherOpen, again: host.Dictation.Repeatable).Kind != CommandKind.None))
        {
            _tried = true;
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
        var attending = Attending;
        // Right after a command, what follows it is its next step, however it's put: "to the QoreBit chat", "in type hello".
        if (command.Kind == CommandKind.None && attending && !_typing && !goingOn && CommandSteps.Split(heard.Text) is [var step]
            && Commands.Parse(step, host.Settings.Words, host.Navigator.MarksShown, handsFree: true, switcher: host.Navigator.SwitcherOpen, again: host.Dictation.Repeatable) is { Kind: not CommandKind.None } next)
        {
            command = next;
            go = next.Go;
            if (go is { Kind: NavKind.Type })
            {
                await host.Dictation.WriteAsync(go.Target, go.ThenEnter);
                _typedAt = go.ThenEnter ? DateTime.MinValue : DateTime.UtcNow;
                return true;
            }
        }
        var bare = heard.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length == 1;
        var risky = go is { Kind: NavKind.Keys, Target: "back" or "forward" or "cut" or "pasted" or "backspace" or "refresh" or "escape" or "redo" }
            || go is null && command.Kind is CommandKind.Undo or CommandKind.Tab or CommandKind.ScratchThat;
        if (bare && risky && !attending && !_typing) return false;
        // "Close it", "send it", "delete that": two words from a conversation in the room could close a window, send a
        // half-written message or delete what's marked. They count once Dilo is being talked to (a command or some
        // typing just before, or its name); said in full ("close this window", "press enter") they always count.
        var few = heard.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length <= 2;
        var costly = go is { Kind: NavKind.Window, Target: "close" } or { Kind: NavKind.Keys, Target: "close tab" }
            || command.Kind == CommandKind.Delete
            || command.Kind == CommandKind.Enter && SendIt().IsMatch(heard.Text);
        if (few && costly && !attending && !_typing && !byName) return false;
        // "Click Send", "click Delete", "click Pay now": said across the room to someone else, it would send, delete or
        // pay here, and that can't be taken back. Cold, it waits to be said to Dilo.
        if (cold && !byName && go is { Kind: NavKind.Click or NavKind.DoubleClick } && Commits().IsMatch(go.Target)) { _waits = true; return false; }
        if (go is not null && !_typing)
        {
            _tried = true;
            // Cold, what isn't found is dropped here: only what's plainly said to Dilo is ever passed to the AI.
            var did = await host.Dictation.RunHandsFreeAsync(command, cold && !byName ? null : heard.Text);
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
            _tried = true;
            var did = await host.Dictation.RunHandsFreeAsync(command, command.Kind == CommandKind.Delete ? heard.Text : null);
            if (did) _commandAt = DateTime.UtcNow;
            return did;
        }
        // Said to Dilo by name, in other words: the AI works out what's meant.
        if (byName) { _tried = true; return await host.Dictation.AskAsync(ByName().Replace(heard.Text, "")); }
        // Or plainly an order, put in a way Dilo doesn't know ("pull up the thing I had open"): the AI works it out too.
        // Not cold: talk in the room ("open the door for him") stays on this PC.
        if (!cold && host.Ai is not null && Order().IsMatch(heard.Text) && heard.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length <= 14)
        {
            _tried = true;
            return await host.Dictation.AskAsync(heard.Text);
        }
        // It would be a command with the key held, or said to Dilo: the pill says how.
        _waits = cold && (Order().IsMatch(heard.Text)
            || Commands.Parse(heard.Text, host.Settings.Words, host.Navigator.MarksShown, handsFree: true, switcher: host.Navigator.SwitcherOpen, again: host.Dictation.Repeatable).Kind != CommandKind.None);
        return false;
    }

    public void Dispose() => Stop();

    [GeneratedRegex(@"^\W*(?:(?:press|hit|push|tap) )?(?:the )?(?:enter|return)(?: key)?\W*$|^\W*send(?: it| the message)?\W*$", RegexOptions.IgnoreCase)] private static partial Regex PlainEnter();
    [GeneratedRegex(@"^\W*(?:(?:okay|ok|please)[\s,]+)?(?:go(?: back| over)? to|switch(?: back| over)? to|open(?: up)?|take me to|bring up|pull up|show me)\s", RegexOptions.IgnoreCase)] private static partial Regex GoesThere();
    [GeneratedRegex(@"^\W*(?:(?:hey|okay|ok)[\s,]+)?dilo\b[\s,.!]*", RegexOptions.IgnoreCase)] private static partial Regex ByName();
    [GeneratedRegex(@"^\W*send(?: it| that| this)?\W*$", RegexOptions.IgnoreCase)] private static partial Regex SendIt();
    [GeneratedRegex(@"\b(?:send|submit|post|publish|delete|remove|discard|erase|pay|buy|purchase|order|checkout|check out|confirm|approve|sign out|log out|unsubscribe|reply all|empty)\b", RegexOptions.IgnoreCase)] private static partial Regex Commits();
    [GeneratedRegex(@"^\W*(?:please )?(?:open|close|launch|click|press|scroll|minimi[sz]e|maximi[sz]e|go (?:to|back|on)|switch (?:to|over)|bring up|pull up|show me|search for|look up|take me to)\b", RegexOptions.IgnoreCase)] private static partial Regex Order();
}
