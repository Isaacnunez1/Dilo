using System.Windows;
using Dilo.App.Platform;
using Dilo.App.Views;
using Dilo.Core.Ai;
using Dilo.Core.Speech;
using Dilo.Core.Storage;
using Dilo.Core.Text;

namespace Dilo.App.Dictation;

/// <summary>
/// One dictation from start to end: the talk key goes down → the microphone opens, and the words show in the
/// pill as they're heard, phrase by phrase, while the AI cleans up each finished phrase → the key comes up →
/// the last phrase is heard and cleaned up, and the text is typed where you were writing. Then, for a few
/// seconds, any word can be clicked in the pill and changed.
/// </summary>
internal sealed class DictationController
{
    /// <summary>Holding the key for less than this without talking is taken as an accident.</summary>
    private static readonly TimeSpan Tap = TimeSpan.FromMilliseconds(350);
    /// <summary>A dictation stops by itself after this long.</summary>
    private static readonly TimeSpan Longest = TimeSpan.FromMinutes(6);
    /// <summary>Longer dictations can't be changed from the pill (selecting them back would be slow and fragile).</summary>
    private const int LongestToChange = 1500;

    private readonly DiloHost _host;
    private readonly Func<DiloSettings, ISoundSource> _makeSource;
    private readonly System.Windows.Threading.DispatcherTimer _limit = new();
    private readonly System.Windows.Threading.DispatcherTimer _peek = new() { Interval = TimeSpan.FromMilliseconds(450) };
    private State _state = State.Idle;
    /// <summary>Which key is held: the one that types what's said, or the one that carries it out.</summary>
    private Dilo.Core.Input.KeyRole _role;
    /// <summary>Steps still to do once the person has said which of several things they meant.</summary>
    private (IReadOnlyList<string> Steps, DateTime At)? _later;
    private ISoundSource? _source;
    private LiveSession? _session;
    private LiveDraft? _draft;
    private DateTime _downAt;
    private (uint Pid, string? Name, bool Elevated) _target;
    private Task<WritingContext?>? _context;
    private readonly Polisher _polisher = new();
    private Typed? _last;

    private enum State { Idle, Listening, Writing }

    /// <summary>What was last typed, and where, so a word in it can be changed.</summary>
    private sealed record Typed(string Heard, string Text, string Sent, uint Pid, string HistoryKey, bool SpaceAfter, bool Lead = false)
    {
        public DateTime At { get; init; } = DateTime.UtcNow;
    }

    /// <summary>Hands-free commands and "…and type" in progress. They can nest inside a talk-key command, and never touch <see cref="_state"/>.</summary>
    private int _others;
    public bool Idle => _state == State.Idle && _others == 0;
    /// <summary>The talk key's own dictation is being heard or written.</summary>
    public bool TalkKeyBusy => _state != State.Idle;
    /// <summary>The talk key is held.</summary>
    public bool Listening => _state == State.Listening;
    public string? LastText { get; private set; }
    /// <summary>How the last dictation was polished, for the settings window and CI checks.</summary>
    public Polished? LastPolished { get; private set; }
    /// <summary>How many times the words in the pill changed during the last dictation (for CI checks).</summary>
    public int LiveUpdates { get; private set; }
    /// <summary>The last sound source, for CI checks that play a recording.</summary>
    public ISoundSource? LastSource { get; private set; }
    public event Action<Heard>? Finished;

    public DictationController(DiloHost host, Func<DiloSettings, ISoundSource> makeSource)
    {
        _host = host;
        _makeSource = makeSource;
        host.Hook.Down += OnDown;
        host.Hook.StillListening = () => _state == State.Listening;
        host.Hook.Up += role => { if (role == _role) _ = OnUpAsync(); };
        host.Hook.Spoiled += role => { if (role == _role) OnSpoiled(); };
        host.Hook.Escape += role => { if (role == _role) Cancel("Cancelled"); };
        _limit.Interval = Longest;
        _limit.Tick += (_, _) => { _limit.Stop(); _ = OnUpAsync(); };
        _peek.Tick += (_, _) => _session?.Peek();
        _edits.Tick += (_, _) => _ = LookAtEditsAsync(movingOn: false);
    }

    // ---- Learning from what's changed by hand ----

    private sealed record Watched(string Before, string Typed, uint Pid, DateTime At)
    {
        /// <summary>What it looked like a moment ago: a change counts once it has stood still.</summary>
        public string? Seen { get; set; }
    }
    private Watched? _watched;
    private bool _looking;
    private readonly System.Windows.Threading.DispatcherTimer _edits = new() { Interval = TimeSpan.FromSeconds(4) };

    /// <summary>Keeps an eye on what was just typed: if the person puts a word right by hand, Dilo learns it.</summary>
    private void WatchForEdits(string? before, string typed, uint pid)
    {
        _edits.Stop();
        _watched = null;
        if (!_host.Settings.LearnFromEdits || typed.Trim().Length == 0) return;
        before ??= "";
        _watched = new Watched(before.Length > 80 ? before[^80..] : before, typed, pid, DateTime.UtcNow);
        _edits.Start();
    }

    /// <param name="movingOn">The person is starting something new, so what's there now is how they left it.</param>
    private async Task LookAtEditsAsync(bool movingOn)
    {
        if (_watched is not { } watched || _looking) return;
        if (DateTime.UtcNow - watched.At > TimeSpan.FromMinutes(3)) { _edits.Stop(); _watched = null; return; }
        if (!movingOn && !Idle || Native.ForegroundApp().Pid != watched.Pid) return;
        _looking = true;
        try
        {
            var there = await ContextReader.ReadAsync(TimeSpan.FromMilliseconds(800));
            // Something marked is a change half made.
            if (there?.TextBefore is null || there.Selected is { Length: > 0 } || !ReferenceEquals(watched, _watched)) return;
            // While they may still be typing, a word the cursor stands right after isn't finished yet.
            var fixes = EditLearner.Find(watched.Before, watched.Typed, there.TextBefore + there.TextAfter, movingOn ? -1 : there.TextBefore.Length);
            var seen = string.Join("|", fixes.Select(f => f.Was + ">" + f.Now));
            if (fixes.Count == 0 || !movingOn && watched.Seen != seen) { watched.Seen = seen; return; }
            var learned = _host.Settings.Learned;
            var typed = watched.Typed;
            var news = new List<HandFix>();
            var unlearned = false;
            foreach (var fix in fixes)
            {
                var had = learned.FirstOrDefault();
                var count = learned.Count;
                Learning.Learn(learned, fix.Was, fix.Now);
                if (!ReferenceEquals(had, learned.FirstOrDefault())) news.Add(fix);
                else if (learned.Count < count) unlearned = true; // changed back: the lesson behind it is gone
                // Whether it was kept or not, it isn't looked at again.
                typed = Learning.Apply(typed, [new LearnedFix(fix.Was, fix.Now)]).Text;
            }
            _watched = watched with { Typed = typed, Seen = null };
            if (news.Count == 0 && !unlearned) return;
            _host.SaveSettings();
            _host.Raise();
            Log.Write("learning", $"{news.Count} word(s) learned from a change made by hand{(unlearned ? ", and one unlearned" : "")}");
            if (!_host.Pill.Quiet || !Idle) return;
            if (news.Count > 0) _host.Pill.Message($"Learned: “{news[0].Was}” is “{news[0].Now}”", 3);
            else _host.Pill.Message("Got it: Dilo won't change that word again.", 3);
        }
        catch (Exception e) { Log.Write("learning", e); }
        finally { _looking = false; }
    }

    private void OnDown(Dilo.Core.Input.KeyRole role)
    {
        var pill = _host.Pill;
        if (_host.Settings.Paused) return;
        if (!Idle)
        {
            // Still busy with the last one: say so, or the person talks to a key that isn't listening.
            if (_state != State.Listening) pill.Message("One moment: Dilo is still finishing the last one. Then hold the key again.", 2.5);
            return;
        }
        // A scroll that was going by itself stops the moment a key of Dilo's goes down: that's how it's stopped by hand.
        _stoppedScroll = _host.Navigator.StopGlide();
        _ = LookAtEditsAsync(movingOn: true);
        _role = role;
        var commanding = role == Dilo.Core.Input.KeyRole.Command;
        var sending = role == Dilo.Core.Input.KeyRole.Send;
        if (!_host.Listener.Ready)
        {
            if (_host.Loading is { } loading) pill.Message($"Dilo is getting {loading.Name} ready. One moment.", 2.5);
            else if (_host.Downloads.Count > 0) pill.Message("Dilo's voice engine is still downloading.", 2.5);
            else { pill.Message("Dilo needs its voice first: press Download in Dilo's window.", 4); _host.ShowSettings(); _host.Window?.ShowFirstStep(); }
            return;
        }

        var settings = _host.Settings;
        _target = Native.ForegroundApp();
        var ai = _host.Ai;
        // Read what's already written (and any selected text, for voice commands) while the person talks.
        var sees = ai is not null && settings.AiSeesContext;
        // What's sent elsewhere has nothing to do with the text in the window in front.
        _context = sending ? null : sees || settings.VoiceCommands || commanding ? ContextReader.ReadAsync(TimeSpan.FromMilliseconds(800)) : null;
        var draft = MakeDraft(sees ? _context : null, sending ? SendName : null);

        var session = _host.Listener.Start();
        var source = _makeSource(settings);
        source.Samples += s => session.Add(s);
        source.Level += pill.SetLevel;
        LiveUpdates = 0;
        session.Progress += words =>
        {
            // Spoken marks become symbols, and a closing "enter" is a command: neither is left to the AI to guess at.
            var said = Said(words.Done);
            // A command isn't cleaned up as writing: it's carried out as it was said.
            if (!commanding) draft.Update(_host.Settings.VoiceCommands ? Commands.BeforeEnter(said, _host.Settings.Words) ?? said : said);
            if (settings.LiveWords) Application.Current.Dispatcher.BeginInvoke(() => ShowLive(session, draft));
        };
        draft.Revised += (_, _) =>
        {
            if (settings.LiveWords) Application.Current.Dispatcher.BeginInvoke(() => ShowLive(session, draft));
        };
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
        _draft = draft;
        _state = State.Listening;
        _downAt = DateTime.UtcNow;
        _limit.Start();
        if (settings.LiveWords) _peek.Start();
        _peak = 0;
        source.Level += level => { if (level > _peak) _peak = level; };
        // With an administrator's app in front Windows only tells Dilo the shortcut was pressed, not when it's let go:
        // there it's pressed once to start and once more to finish, and the pill says so.
        var tapped = _host.Hook.Tapped == role;
        var again = tapped ? $"Press {(commanding ? _host.Hook.CommandShortcut : sending ? _host.Hook.SendShortcut ?? _host.Hook.Shortcut : _host.Hook.Shortcut).Name} again when you're done" : null;
        var label = again is not null ? (sending ? "To " + SendName + ". " : commanding ? "Command. " : "") + again : sending ? "To " + SendName : null;
        void Show()
        {
            if (settings.Sounds) Sounds.Start();
            pill.Listening(commanding, label);
        }
        // A shortcut of only Ctrl, Alt, Shift and Win is also the start of Windows' own (Win + Shift + S, Ctrl + Win + D):
        // the sound and the pill wait a moment, and stay away when a third key shows it wasn't meant for Dilo. The
        // microphone is already open, so no word is lost.
        var shortcut = commanding ? _host.Hook.CommandShortcut : sending ? _host.Hook.SendShortcut ?? _host.Hook.Shortcut : _host.Hook.Shortcut;
        if (tapped || shortcut.Main is not null) Show();
        else _ = ShowSoonAsync(source, Show);
        if (commanding && settings.NumbersOnHold && !tapped) _ = NumbersWhileHeldAsync(source);
    }

    private float _peak;

    private async Task ShowSoonAsync(ISoundSource press, Action show)
    {
        await Task.Delay(140);
        if (ReferenceEquals(_source, press) && _state == State.Listening) show();
    }

    /// <summary>
    /// With the command key held a moment, what can be clicked gets a number, in any app and on any page: the person
    /// sees what there is to say. Saying a number clicks it; saying anything else does that, and the numbers go.
    /// </summary>
    private async Task NumbersWhileHeldAsync(ISoundSource press)
    {
        bool Held() => ReferenceEquals(_source, press) && _state == State.Listening;
        try
        {
            await Task.Delay(300); // a quick tap shows nothing
            if (!Held() || _host.Navigator.MarksShown) return;
            if (await _host.Navigator.NumbersWhileHeldAsync(Native.GetForegroundWindow(), Held)) _heldMarks = _host.Navigator.MarksVersion;
        }
        catch (Exception e) { Log.Write("numbers", e.GetType().Name); }
    }
    /// <summary>The numbers that came up by themselves with the key held (their <see cref="Navigator.MarksVersion"/>); 0 for none.</summary>
    private int _heldMarks;

    /// <summary>Numbers that came up with the key go with it, unless what was said put up its own (an area's numbers, "which one?").</summary>
    private void DropHeldMarks()
    {
        if (_heldMarks == 0) return;
        if (_host.Navigator.MarksShown && _host.Navigator.MarksVersion == _heldMarks) _host.Navigator.HideMarks();
        _heldMarks = 0;
    }

    /// <summary>Where the send key writes: "Claude" unless the person chose another app.</summary>
    private string SendName => _host.Settings.SendTo.Trim() is { Length: > 0 } to ? to : "Claude";

    private LiveDraft MakeDraft(Task<WritingContext?>? context, string? forApp = null)
    {
        var settings = _host.Settings;
        var app = settings.AiSeesContext ? forApp ?? _target.Name : null;
        return new LiveDraft(_polisher, settings.Words.ToList(), _host.Ai, r =>
        {
            var c = context is { IsCompletedSuccessfully: true } ? context.Result : null;
            return r with { App = app, WindowTitle = c?.Title, TextBefore = c?.TextBefore };
        }, settings.Learned.ToList());
    }

    /// <summary>What was heard, with "question mark" and the like as symbols.</summary>
    private string Said(string heard) => _host.Settings.VoiceCommands ? SpokenMarks.Apply(heard) : heard;

    /// <summary>The words so far in the pill: cleaned-up phrases, then the rest as heard, then a guess at what's still being said.</summary>
    private void ShowLive(LiveSession session, LiveDraft draft)
    {
        if (!ReferenceEquals(session, _session)) return;
        var words = session.Words;
        var (heard, polished) = draft.SoFar;
        var said = Said(words.Done);
        var done = said.StartsWith(heard, StringComparison.Ordinal) && heard.Length > 0
            ? (polished + " " + said[heard.Length..].Trim()).Trim()
            : said;
        done = SoundAlike.Apply(done, _host.Settings.Words).Text;
        LiveUpdates++;
        _host.Pill.SetLive(done, words.Partial);
    }

    /// <summary>After anything Dilo did for a hands-free phrase or a typed request: the pill never stays on "Writing" with nothing coming.</summary>
    private void Rest()
    {
        _others--;
        if (Idle && _host.Pill.Working) _host.Pill.HideNow();
    }

    /// <summary>
    /// Another key was pressed while the shortcut was held. Right at the start that's a shortcut of Windows' own
    /// (Ctrl + Win + D), and Dilo steps aside without a word. Well into a sentence it's a finger brushing a key: what
    /// was said so far is typed, not thrown away.
    /// </summary>
    private void OnSpoiled()
    {
        if (_state != State.Listening) return;
        if (DateTime.UtcNow - _downAt > TimeSpan.FromSeconds(1.5) && _session?.HeardSpeech == true) _ = OnUpAsync();
        else Cancel();
    }

    private async Task OnUpAsync()
    {
        if (_state != State.Listening || _session is not { } session || _draft is not { } draft) return;
        _limit.Stop();
        _peek.Stop();
        _host.Hook.TapOver();
        var source = _source;
        _source = null;
        _session = null;
        _draft = null;
        _state = State.Writing;
        // A headset pulled out mid-sentence can make stopping it fail: what was heard is still written.
        try { source?.Stop(); source?.Dispose(); }
        catch (Exception e) { Log.Write("microphone", e); }
        var pill = _host.Pill;

        try
        {
            if (DateTime.UtcNow - _downAt < Tap && !session.HeardSpeech)
            {
                pill.HideNow();
                return;
            }
            var settings = _host.Settings;
            if (settings.Sounds) Sounds.Stop();
            pill.Writing();

            var heard = await session.FinishAsync();
            if (heard.NobodySpoke)
            {
                if (_stoppedScroll) pill.Done("Stopped", 1);
                // Not a sound in over a second of holding: that's the microphone, not the person.
                else if (_peak <= 0.02f && DateTime.UtcNow - _downAt > TimeSpan.FromSeconds(1.2))
                    pill.Message("Dilo heard no sound at all. Check which microphone is chosen in Dilo's window, and that Windows lets apps use it (Settings › Privacy › Microphone).", 7);
                else pill.Message("Didn't catch that", 1.6);
                return;
            }

            var context = _context is { } c ? await c : null;
            // The numbers that came up with the key were only an offer: unless a number was said, they go before anything is done.
            if (_heldMarks != 0 && _host.Navigator.MarksShown && _host.Navigator.MarksVersion == _heldMarks
                && Commands.Parse(heard.Text, settings.Words, marksShown: true, handsFree: true).Go?.Kind is not (NavKind.Number or NavKind.ShowNumbers or NavKind.ShowGrid))
            {
                _host.Navigator.HideMarks();
                _heldMarks = 0;
            }
            if (_role == Dilo.Core.Input.KeyRole.Command) await RunSpokenAsync(heard.Text, context);
            else if (_role == Dilo.Core.Input.KeyRole.Send) await SendAwayAsync(heard, draft);
            // A saved phrase, said on its own ("my address"): its text, exactly as saved.
            else if (Snippets.Find(heard.Text, settings.Snippets) is { } snippet) await InsertAsync(snippet, heard, context);
            else await ActAsync(heard, draft, context);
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
            DropHeldMarks();
            if (Idle && pill.Working) pill.HideNow(); // nothing more is coming
        }
    }

    /// <summary>Carries out what was heard if it's a command; otherwise cleans it up and types it.</summary>
    /// <param name="asWords">It's words for sure ("type …"), never a command.</param>
    /// <param name="ready">The words already tidied up, when that was done beforehand.</param>
    /// <param name="only">The one window the words may go to: if another is in front by then, nothing is typed.</param>
    private static int Words(string text) => text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;

    /// <summary>For "Your week": numbers only, never the words.</summary>
    private void Count(Heard heard, Polished polished)
    {
        _host.Tally.AddDictation(Words(polished.Text), heard.Transcription?.AudioSeconds ?? 0, polished.WordFixes.Count);
        _ = TipAsync(afterCommand: false);
    }

    /// <summary>Off in CI checks, which look at what the pill says.</summary>
    public bool TipsOn { get; set; } = true;

    /// <summary>A tip, once the pill has said what it had to say about what was just done.</summary>
    private async Task TipAsync(bool afterCommand)
    {
        try
        {
            var settings = _host.Settings;
            if (!TipsOn || !settings.Tips) return;
            var (dictations, commands) = _host.Tally.Counts();
            var today = DateTime.Now.ToString("yyyy-MM-dd");
            if (Tips.Next(dictations, commands, settings.Snippets.Count, settings.TipsSeen, settings.TipDay, today, settings.TalkKeyName, settings.CommandShortcut.Name, afterCommand) is not { } tip) return;
            await Task.Delay(3200);
            // Not over something the person is in the middle of: it waits for another time.
            if (!Idle || !_host.Pill.Quiet || _host.Navigator.MarksShown) return;
            settings.TipsSeen.Add(tip.Id);
            settings.TipDay = today;
            _host.SaveSettings();
            _host.Pill.Message(tip.Text, 8);
        }
        catch (Exception e) { Log.Write("tip", e.GetType().Name); }
    }

    /// <summary>Types a saved phrase as it was saved: no clean-up, no AI, line breaks kept. "Scratch that" takes it out again.</summary>
    private async Task InsertAsync(Snippet snippet, Heard heard, WritingContext? context)
    {
        var pill = _host.Pill;
        var settings = _host.Settings;
        var now = Native.ForegroundApp();
        if (now.Pid != _target.Pid) { _target = now; context = null; }
        var text = snippet.Text;
        var lead = !text.Contains('\n') && TextCleanup.NeedsSpaceBefore(context?.TextBefore, text);
        if (lead) text = " " + text;
        var canType = !_target.Elevated || Native.SelfElevated();
        var outcome = await Typist.TypeAsync(text, settings.RestoreClipboard, canType);
        if (outcome == Typist.Outcome.CopiedOnly) { _last = null; pill.Message("Copied. That app runs as administrator, so press Ctrl + V to paste it.", 5); return; }
        _wrote = true;
        _undo = null; _undoDelete = null;
        LastText = snippet.Text;
        _last = new Typed(heard.Text, snippet.Text, text, _target.Pid, Guid.NewGuid().ToString("N"), false, lead);
        // What it saved the person typing counts; the words themselves are theirs, and aren't kept in the transcript twice.
        _host.Tally.AddDictation(Words(snippet.Text), heard.Transcription?.AudioSeconds ?? 0);
        pill.Done($"“{snippet.Cue.Trim()}”", 1.4);
        Finished?.Invoke(heard);
    }

    private async Task ActAsync(Heard heard, LiveDraft draft, WritingContext? context, bool asWords = false, bool enterAfter = false,
        Polished? ready = null, IntPtr only = default)
    {
        var pill = _host.Pill;
        var settings = _host.Settings;
        {
            // Numbers on the screen (or the window switcher) are a question Dilo asked. The answer ("five", "hide numbers",
            // "next") is taken with either key, and never typed.
            if (!asWords && (_host.Navigator.MarksShown || _host.Navigator.SwitcherOpen)
                && Commands.Parse(heard.Text, settings.Words, _host.Navigator.MarksShown, switcher: _host.Navigator.SwitcherOpen) is { Kind: CommandKind.Navigate, Go: { } answer } reply
                && (answer.Kind is NavKind.Number or NavKind.Hide || answer.Kind == NavKind.Window && answer.Target.StartsWith("switcher ", StringComparison.Ordinal)))
            {
                await RunCommandAsync(reply, context, sure: true);
                return;
            }
            var command = settings.VoiceCommands && !asWords ? Commands.Parse(heard.Text, settings.Words) : VoiceCommand.None;
            // "Remove the login page" took those words out, they put them back, and say it again: it was a sentence all along.
            var meant = _meantWords;
            _meantWords = null;
            if (meant is { } again && command.Kind == CommandKind.Delete && DateTime.UtcNow - again.At < TimeSpan.FromMinutes(3) && string.Equals(Letters(again.Said), Letters(heard.Text), StringComparison.OrdinalIgnoreCase))
                command = VoiceCommand.None;
            // The dictation key writes. Clicking, opening and moving about belong to the command key (and hands-free):
            // "go to the store" said here is a sentence. Only what edits the text being written is acted on.
            var soundsLikeCommand = command.Kind == CommandKind.Navigate && !asWords
                && command.Go is { Kind: not (NavKind.Number or NavKind.Type) } && heard.Transcription is not null;
            if (command.Kind == CommandKind.Navigate) command = VoiceCommand.None;
            // What isn't there ("delete everything from Monday to Friday", "open the door", said to a colleague) is typed,
            // unless there's nowhere to type.
            var orType = command.Kind == CommandKind.Delete
                || command.Kind == CommandKind.Rewrite && _host.Ai is not null && string.IsNullOrWhiteSpace(context?.Selected) && context?.CanWrite != false;
            // Dilo's own reading can miss (a name it misheard, another way of saying it): then the AI works out what
            // was meant, from what's open and on the screen. The same when there's nowhere to type at all.
            var spoken = heard.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
            var canAsk = !asWords && _host.Ai is not null && spoken is >= 2 and <= 24 && command.Kind == CommandKind.Delete;
            _missed = null; _missedWords = false;
            if (command.Kind != CommandKind.None && await RunCommandAsync(command, context, quiet: orType || canAsk))
            {
                if (command.Kind == CommandKind.Delete && DeletePart.Parse(command.Instruction, bare: true) is { Bare: true }) _readOut = heard.Text;
                return;
            }
            var missed = _missed;
            var perhapsWords = _missedWords;
            // A sentence that starts with "delete" or "remove" and names nothing that's here is a sentence: typed without a wait.
            if (canAsk && missed is null && DeletePart.Parse(command.Instruction, bare: true) is { Bare: true }) canAsk = false;
            var judged = canAsk ? await AskAiAsync(heard.Text, context) : null;
            if (judged == true) return;
            // The AI read it, with the text in front of it, as a sentence: then it is one.
            if (judged == false && perhapsWords) missed = null;
            // A command for sure, and it can't be done: say so, never type it.
            if (missed is not null)
            {
                // "Delete tomorrow morning" with no such words here was most likely a correction; if it was a sentence after all, one click types it.
                if (perhapsWords) pill.Offer(missed, "Type it instead", () => _ = WriteAsync(heard.Text, enterAfter));
                else pill.Message(missed, 3);
                return;
            }

            // Judged on what was heard: the AI might "fix" a misheard enter into something else.
            var said = Said(heard.Text);
            var beforeEnter = settings.VoiceCommands ? Commands.BeforeEnter(said, settings.Words) : null;
            if (beforeEnter is not null && Commands.Parse(beforeEnter) is { Kind: CommandKind.Mark } markThenEnter)
            {
                await RunCommandAsync(markThenEnter, context);
                await RunCommandAsync(new VoiceCommand(CommandKind.Enter), context);
                return;
            }

            var ai = _host.Ai;
            if (ai is not null) pill.Writing("Polishing");
            var polished = ready ?? await draft.FinishAsync(beforeEnter ?? said, AiModels.Wait(settings.AiWaitSeconds,
                biggerModel: settings.Ai == AiChoice.Claude && settings.ClaudeModel != ClaudeFixer.DefaultModel, heard.Text));
            LastPolished = polished;
            if (settings.VoiceCommands && !asWords && polished.Command is { } instruction && heard.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length <= 14)
            {
                // The AI judged the whole dictation an instruction to Dilo (a misheard command, or one in other words).
                var asCommand = Commands.Parse(instruction) is { Kind: not CommandKind.None } known ? known : new VoiceCommand(CommandKind.Rewrite, instruction);
                _missed = null;
                // Only what edits the text: getting around the PC is for the command key.
                if (asCommand.Kind != CommandKind.Navigate && await RunCommandAsync(asCommand, context, quiet: true)) return;
                var noLuck = _missed;
                if (asCommand.Kind == CommandKind.Delete && await AskAiAsync(heard.Text, context) == true) return;
                if (noLuck is not null) { pill.Message(noLuck, 3); return; }
                // Nothing for it to act on here: type the words after all.
            }
            if (polished.AiProblem is { } problem) _host.ReportAiProblem(problem);
            else if (ai is not null) _host.ReportAiProblem(null);

            var thenEnter = beforeEnter is not null || enterAfter;
            if (settings.VoiceCommands)
            {
                polished = polished with { Text = Commands.LineBreaks(polished.Text) };
                if (!thenEnter && Commands.BeforeEnter(polished.Text, settings.Words) is { } words)
                {
                    // "…press enter": type the words, then Enter (no space after: the message is being sent).
                    polished = polished with { Text = words };
                    thenEnter = true;
                }
            }
            var text = thenEnter ? polished.Text : TextCleanup.ForTyping(polished.Text, settings.SpaceAfter);
            // It goes to the window in front now, which may not be the one that was in front when the key went down.
            if (only != IntPtr.Zero && Native.GetForegroundWindow() != only) return; // meant for one window, and it's no longer in front
            var now = Native.ForegroundApp();
            if (now.Pid != _target.Pid) { _target = now; context = null; }
            var lead = TextCleanup.NeedsSpaceBefore(context?.TextBefore, text);
            if (lead) text = " " + text;
            // Windows won't let an ordinary app type into one running as administrator (Afina, for one).
            var canType = !_target.Elevated || Native.SelfElevated();
            var outcome = text.Length == 0 && thenEnter ? Typist.Outcome.Typed : await Typist.TypeAsync(text, settings.RestoreClipboard, canType);
            if (outcome == Typist.Outcome.Typed) _wrote = true;
            if (thenEnter && outcome == Typist.Outcome.Typed && only != IntPtr.Zero && Native.GetForegroundWindow() != only)
            {
                // Written, but another window took the front before it could be sent: Enter isn't pressed somewhere else.
                pill.Message("Written, but not sent: another window came to the front.", 5);
                return;
            }
            if (thenEnter && outcome == Typist.Outcome.Typed)
            {
                await Typist.PressEnterAsync();
                // Sent: nothing is left to change or scratch.
                LastText = polished.Text;
                _last = null;
                _undo = null; _undoDelete = null;
                Count(heard, polished);
                if (settings.KeepHistory && text.Length > 0)
                    _host.History.Add(new global::Dilo.Core.Storage.Dictation(DateTimeOffset.Now, polished.Text, _target.Name, heard.Transcription?.EngineId ?? "",
                        Math.Round(heard.Transcription?.AudioSeconds ?? 0, 1), Math.Round(heard.Transcription?.Took.TotalSeconds ?? 0, 2),
                        Heard: polished.Changed ? polished.Heard : null, FixedBy: polished.Changed ? polished.FixedBy : null));
                pill.Done("Typed and sent", 1.2);
                Finished?.Invoke(heard);
                return;
            }
            LastText = polished.Text;
            var key = Guid.NewGuid().ToString("N");
            Count(heard, polished);
            if (settings.KeepHistory)
                _host.History.Add(new global::Dilo.Core.Storage.Dictation(DateTimeOffset.Now, polished.Text, _target.Name, heard.Transcription?.EngineId ?? "",
                    Math.Round(heard.Transcription?.AudioSeconds ?? 0, 1), Math.Round(heard.Transcription?.Took.TotalSeconds ?? 0, 2),
                    Heard: polished.Changed ? polished.Heard : null, FixedBy: polished.Changed ? polished.FixedBy : null, Id: key));

            if (outcome == Typist.Outcome.CopiedOnly)
            {
                _last = null;
                pill.Message("Copied. That app runs as administrator, so press Ctrl + V to paste it.", 5);
            }
            else
            {
                _undo = null; _undoDelete = null; // undoing is about the newest thing
                _last = new Typed(polished.Heard, polished.Text, text, _target.Pid, key, settings.SpaceAfter, lead);
                WatchForEdits(context?.TextBefore, polished.Text, _target.Pid);
                // Someone used to the one key: say where commands went, without getting in the way.
                if (soundsLikeCommand) pill.Message($"Typed. To have Dilo do it, hold {settings.CommandShortcut.Name} instead.", 4);
                else if (settings.ReviewAfter) ShowReview(_last, polished.Changed ? 5 : 3.5);
                else pill.Done();
            }
            Finished?.Invoke(heard);
        }
    }

    // ---- Hands-free, and "…and type …" ----

    /// <summary>Types words that didn't come from the talk key, in the box with focus, or else in the window's message box.</summary>
    public async Task WriteAsync(string words, bool enter, bool commandsToo = false)
    {
        _others++;
        try
        {
            if (!commandsToo && !await ScreenReader.CanWriteAsync() && !await _host.Navigator.FocusMessageBoxAsync())
            {
                _host.Pill.Message("Click in a box first, then say “type”.", 3);
                return;
            }
            _target = Native.ForegroundApp();
            var context = ContextReader.ReadAsync(TimeSpan.FromMilliseconds(800));
            var read = await context;
            if (commandsToo && Snippets.Find(words, _host.Settings.Snippets) is { } snippet) { await InsertAsync(snippet, new Heard(words, null, false), read); return; }
            var draft = MakeDraft(_host.Settings.AiSeesContext ? context : null);
            await ActAsync(new Heard(words, null, false), draft, read, asWords: !commandsToo, enterAfter: enter);
        }
        catch (Exception e)
        {
            Log.Write("writing", e);
            _host.Pill.Message("Something went wrong. Try again.", 3);
        }
        finally { Rest(); }
    }

    /// <summary>Words for the chat the send key writes to, from outside a key session ("tell Claude …", checks).</summary>
    public async Task<bool> SendAsync(string words)
    {
        if (_state != State.Idle || words.Trim().Length == 0) return false;
        _others++;
        try
        {
            _target = Native.ForegroundApp();
            return await SendAwayAsync(new Heard(words.Trim(), null, false), MakeDraft(null, SendName));
        }
        catch (Exception e)
        {
            Log.Write("send", e);
            _host.Pill.Message("Something went wrong. Try again.", 3);
            return false;
        }
        finally { Rest(); }
    }

    /// <summary>
    /// The send key: what was dictated goes to a chat in another app (Claude, unless the person chose otherwise) and is
    /// sent, and the person is put back in the window they were working in. They never have to go there themselves.
    /// </summary>
    private async Task<bool> SendAwayAsync(Heard heard, LiveDraft draft)
    {
        var pill = _host.Pill;
        var settings = _host.Settings;
        var to = SendName;
        var home = Native.GetForegroundWindow();
        bool Lost(string why)
        {
            // Nothing said is thrown away: it's in the transcript, to copy from.
            if (settings.KeepHistory)
                _host.History.Add(new global::Dilo.Core.Storage.Dictation(DateTimeOffset.Now, heard.Text, to, heard.Transcription?.EngineId ?? "",
                    Math.Round(heard.Transcription?.AudioSeconds ?? 0, 1), Math.Round(heard.Transcription?.Took.TotalSeconds ?? 0, 2)));
            pill.Message(why + (settings.KeepHistory ? " Your words are in Dilo's transcript." : ""), 6);
            return false;
        }
        // The app by that name, or the browser tab that is that site ("Claude in Chrome", "my personal Claude"). Never a
        // window that only has the word in its title: the message would be typed into the wrong place.
        var place = await _host.Navigator.FindPlaceAsync(to, cycle: false, habits: false) is { PickRank: 0, Pick: { } found0 } ? found0 : null;
        if (place is null) return Lost($"{to} isn't open, so nothing was sent.");
        var window = place.Window;
        // Tidied up before going anywhere: the other window is only in front for as long as the writing takes.
        var said = Said(heard.Text);
        var cut = settings.VoiceCommands ? Commands.BeforeEnter(said, settings.Words) : null;
        if (_host.Ai is not null) pill.Writing("Polishing");
        var ready = await draft.FinishAsync(cut ?? said, AiModels.Wait(settings.AiWaitSeconds,
            biggerModel: settings.Ai == AiChoice.Claude && settings.ClaudeModel != ClaudeFixer.DefaultModel, heard.Text));
        await Typist.WaitForKeysUpAsync();
        _host.Navigator.HideMarks();
        Native.GetCursorPos(out var pointer);
        if ((window.Handle != home || place.Tab is { Active: false }) && !await _host.Navigator.ShowPlaceAsync(place))
        {
            if (Native.GetForegroundWindow() != home && settings.SendReturn && home != IntPtr.Zero) await Desk.ShowAsync(home);
            return Lost($"Dilo couldn't bring {to} forward, so nothing was sent.");
        }
        async Task BackAsync()
        {
            if (settings.SendReturn && home != IntPtr.Zero && home != window.Handle)
            {
                await Desk.ShowAsync(home);
                Native.SetCursorPos(pointer.X, pointer.Y); // the mouse went to the message box; it goes back too
            }
        }
        try
        {
            await Task.Delay(250);
            if (settings.SendChat.Trim() is { Length: > 0 } chat)
            {
                // Only a chat that's plainly the one, and only in that window: a wrong chat would get the message.
                if (!await _host.Navigator.OpenChatHereAsync(SoundAlike.Apply(chat, settings.Words).Text, window.Handle))
                {
                    await BackAsync();
                    return Lost($"Dilo didn't find the “{chat}” chat in {to}, so nothing was sent.");
                }
            }
            // Apps built on a browser (Claude's is one) only describe their boxes once they've been asked: ask again before giving up.
            var found = false;
            for (var look = 0; look < 4 && !found; look++)
            {
                if (look > 0) await Task.Delay(450);
                if (Native.GetForegroundWindow() != window.Handle) break;
                found = await _host.Navigator.FocusMessageBoxAsync() || await ScreenReader.CanWriteAsync();
            }
            if (!found || Native.GetForegroundWindow() != window.Handle)
            {
                await BackAsync();
                return Lost(found ? $"Another window came up in front of {to}, so nothing was sent." : $"Dilo didn't find where to write in {to}, so nothing was sent.");
            }
            _target = Native.ForegroundApp();
            var context = await ContextReader.ReadAsync(TimeSpan.FromMilliseconds(800));
            _wrote = false;
            await ActAsync(heard, draft, context, asWords: true, enterAfter: settings.SendEnter, ready: ready, only: window.Handle);
            if (!_wrote)
            {
                await BackAsync();
                return Lost($"Dilo couldn't write in {to}, so nothing was sent.");
            }
            // Left unsent on purpose, the person stays there to read it over.
            if (!settings.SendEnter) return true;
            await Task.Delay(350);
            await BackAsync();
            _host.Tally.AddDictation(Words(heard.Text), heard.Transcription?.AudioSeconds ?? 0);
            pill.Done("Sent to " + to, 1.6);
            return true;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Whatever went wrong on the way, the person isn't left in the other window and their words aren't lost.
            Log.Write("send", e);
            await BackAsync();
            return Lost($"Something went wrong on the way to {to}, so nothing was sent.");
        }
    }
    private bool _wrote;

    /// <summary>A command said hands-free. What Dilo can't place by itself goes to the AI.</summary>
    public async Task<bool> RunHandsFreeAsync(VoiceCommand command, string? said = null)
    {
        if (_state != State.Idle) return false; // the talk key went down meanwhile: it has the floor
        _others++;
        try
        {
            _target = Native.ForegroundApp();
            var startedIn = Native.GetForegroundWindow();
            var context = await ContextReader.ReadAsync(TimeSpan.FromMilliseconds(800));
            var canAsk = said is not null && _host.Ai is not null && command.Kind is CommandKind.Navigate or CommandKind.Delete;
            _missed = null;
            if (await RunCommandAsync(command, context, quiet: canAsk))
            {
                // Where the person was is where "take me back" goes, said hands-free too; and it counts in their week.
                _host.Navigator.Left(startedIn, Native.GetForegroundWindow());
                _host.Tally.AddCommand(); _ = TipAsync(afterCommand: true);
                return true;
            }
            if (!canAsk) return false;
            var missed = _missed;
            if (await AskAiAsync(said!, context) == true) return true;
            _host.Pill.Message(missed ?? (command.Kind == CommandKind.Delete ? "Dilo didn't find those words here, so nothing was changed."
                : "Dilo didn't find that here. Say “show numbers” to pick by number."), 3);
            return false;
        }
        catch (Exception e)
        {
            Log.Write("command", e);
            _host.Pill.Message("Something went wrong. Try again.", 3);
            return false;
        }
        finally { Rest(); }
    }

    /// <summary>
    /// Carries out what was said as a command, from outside a talk-key session (hands-free, checks). Nothing is typed
    /// unless it says "type …". False if it couldn't be done.
    /// </summary>
    public async Task<bool> CommandAsync(string said)
    {
        if (_state != State.Idle) return false; // a key went down meanwhile: it has the floor
        _others++;
        try { return await RunSpokenAsync(said, null); }
        catch (Exception e)
        {
            Log.Write("command", e);
            _host.Pill.Message("Something went wrong. Try again.", 3);
            return false;
        }
        finally { Rest(); }
    }

    /// <summary>
    /// What was said with the command key: every step of it, in order ("go to Claude, to the QoreBit chat and type
    /// hello world"). A step Dilo can't place goes to the AI with the rest; without one, the person is told which
    /// step it was. Never typed as words.
    /// </summary>
    private async Task<bool> RunSpokenAsync(string heard, WritingContext? context)
    {
        var pill = _host.Pill;
        var settings = _host.Settings;
        // Names the person taught Dilo count here too: "core bit" is QoreBit.
        var said = SoundAlike.Apply(heard.Trim(), settings.Words).Text;
        // "Tell Claude to …": the rest is a message for the chat the send key writes to, not steps for Dilo.
        if (settings.SendKey && CommandSteps.Tell(said, SendName) is { } message)
        {
            LastCommand = ["Tell " + SendName + ": " + message];
            return await SendAwayAsync(new Heard(message, null, false), MakeDraft(null, SendName));
        }
        if (HelpCard.Asked(said, handsFree: false))
        {
            pill.HideNow();
            _host.ShowHelp();
            return true;
        }
        // "Take me back" (to the window I was in), "put it back" (the window Dilo just moved).
        var back = BackAsk.Parse(said);
        if (back == BackKind.None && BackAsk.IsPlainUndo(said) && _host.Navigator.JustMoved) back = BackKind.PutBack;
        if (back != BackKind.None)
        {
            LastCommand = [said];
            _host.Tally.AddCommand(); _ = TipAsync(afterCommand: true);
            return back == BackKind.Back ? await _host.Navigator.TakeBackAsync() : _host.Navigator.PutBack();
        }
        var startedIn = Native.GetForegroundWindow();
        var steps = CommandSteps.Split(said).ToList();
        // Something Dilo didn't get before, and learned from what the person said next: it's taken as that.
        if (settings.LearnHabits && steps.Count == 1 && Commands.Parse(steps[0], settings.Words, _host.Navigator.MarksShown, handsFree: true, switcher: _host.Navigator.SwitcherOpen, again: Repeatable).Kind == CommandKind.None
            && Habits.For(settings.Habits, Habits.Phrase, said) is { } meant)
        {
            said = meant;
            steps = CommandSteps.Split(meant).ToList();
        }
        var asSaid = said;
        LastCommand = steps;
        if (steps.Count == 0)
        {
            if (_stoppedScroll) pill.Done("Stopped", 1);
            else pill.Message("Didn't catch that", 1.6);
            return _stoppedScroll;
        }

        // "Which one?" was asked in the middle of something: the number is the answer, and the rest follows.
        var waiting = _later;
        _later = null;
        if (waiting is { } w && steps.Count == 1 && _host.Navigator.MarksShown && DateTime.UtcNow - w.At < TimeSpan.FromMinutes(2)
            && Commands.Parse(steps[0], settings.Words, true, handsFree: true).Go?.Kind == NavKind.Number)
            steps.AddRange(w.Steps);

        _target = Native.ForegroundApp();
        context ??= await ContextReader.ReadAsync(TimeSpan.FromMilliseconds(800));
        Navigation? firstGo = null;
        try
        {
        try
        {
        for (var i = 0; i < steps.Count; i++)
        {
            var command = Commands.Parse(steps[i], settings.Words, _host.Navigator.MarksShown, handsFree: true, switcher: _host.Navigator.SwitcherOpen, again: Repeatable);
            _missed = null;
            var canAsk = _host.Ai is not null;
            // Only a thing that isn't there is passed on quietly; anything else says for itself why it can't be done.
            var quiet = command.Kind is CommandKind.Navigate or CommandKind.Delete;
            if (command.Kind == CommandKind.None || !await RunCommandAsync(command, context, quiet, sure: true))
            {
                var missed = _missed;
                // The AI gets this step and what was to follow, with what's open and on the screen.
                var answer = canAsk ? await AskAiAsync(string.Join(". ", steps.Skip(i)), context) : null;
                if (answer == true) return true;
                var step = steps[i].Length > 46 ? steps[i][..44] + "…" : steps[i];
                pill.Message(missed
                    ?? (command.Kind == CommandKind.Delete ? "Dilo didn't find those words here, so nothing was changed."
                        : command.Go is { Target.Length: > 0 } go && command.Go.Kind is NavKind.Go or NavKind.Chat or NavKind.Click or NavKind.DoubleClick or NavKind.RightClick
                        ? $"Dilo didn't find “{go.Target}”{(i > 0 && _target.Name is { Length: > 0 } app ? " in " + app : "")}. Say “show numbers” to pick by number."
                        : answer == false ? $"“{step}” isn't something Dilo can do. To write it, hold {settings.TalkKeyName}."
                        : $"Dilo didn't get “{step}”. Say it another way, or ask “what can I say?”"), 4.5);
                // What they say next, if it works, is what this meant.
                // (Not when it was plainly a sentence, said with the wrong key: that means nothing.)
                if (command.Kind == CommandKind.None && steps.Count == 1 && answer != false) _notUnderstood = (asSaid, DateTime.UtcNow);
                return false;
            }
            if (i == 0) firstGo = command.Go;
            if (i + 1 == steps.Count) break;
            // It couldn't get there (the window or tab wouldn't come forward) and has said so: what follows was meant for there.
            if (_host.Navigator.Stopped) return true;
            // It asked which of several: the rest waits for the answer.
            if (_host.Navigator.MarksShown && command.Go?.Kind is not (NavKind.ShowNumbers or NavKind.ShowGrid))
            {
                _later = (steps.Skip(i + 1).ToList(), DateTime.UtcNow);
                return true;
            }
            await Task.Delay(command.Go?.Kind is NavKind.Go or NavKind.Chat or NavKind.Click or NavKind.Site or NavKind.Search ? 700 : 250); // it opens or loads
            _target = Native.ForegroundApp();
            context = await ContextReader.ReadAsync(TimeSpan.FromMilliseconds(800));
        }
        LearnPhrase(asSaid, firstGo);
        _host.Tally.AddCommand(); _ = TipAsync(afterCommand: true);
        return true;
        }
        finally { _host.Navigator.Left(startedIn, Native.GetForegroundWindow()); }
        }
        finally { if (_notUnderstood.At != default && DateTime.UtcNow - _notUnderstood.At > TimeSpan.FromSeconds(45)) _notUnderstood = default; }
    }

    /// <summary>
    /// Dilo didn't get something, and what the person said right after worked: the second is what the first meant.
    /// Seen twice, the first way of saying it works by itself from then on.
    /// </summary>
    private void LearnPhrase(string worked, Navigation? go)
    {
        var (missed, at) = _notUnderstood;
        _notUnderstood = default;
        var settings = _host.Settings;
        if (!settings.LearnHabits || missed is null || DateTime.UtcNow - at > TimeSpan.FromSeconds(25)) return;
        // Only going somewhere or doing something on the screen is learned as "what that meant". Enter, deleting, typing
        // and closing a window follow anything at all, and would be a bad thing to have a stray phrase start doing.
        if (go is null || go is { Kind: NavKind.Window, Target: "close" }) return;
        var kind = go.Kind;
        // Not an answer to a question, a repeat, or the same words again.
        if (kind is NavKind.Number or NavKind.Hide or NavKind.ShowNumbers or NavKind.ShowGrid || Habits.Norm(worked) == Habits.Norm(missed) || Habits.Norm(missed).Split(' ').Length < 2) return;
        if (Repeats.Parse(worked, Repeatable) is not null) return;
        var became = Habits.See(settings.Habits, Habits.Phrase, missed, worked);
        _host.SaveSettings();
        if (became) _host.Pill.Message($"Learned: when you say “{missed.TrimEnd('.', '?', '!')}”, you mean “{worked.TrimEnd('.', '?', '!')}”.", 5);
    }
    private (string? Said, DateTime At) _notUnderstood;

    private (VoiceCommand Command, DateTime At)? _done;
    /// <summary>The command just carried out, while "more" or "again" can still mean it (a couple of minutes).</summary>
    public VoiceCommand? Repeatable => _done is { } d && (_host.Navigator.Gliding || DateTime.UtcNow - d.At < TimeSpan.FromMinutes(2)) ? d.Command : null;
    private bool _stoppedScroll;

    /// <summary>The steps of the last command, as Dilo took them (for CI checks).</summary>
    public IReadOnlyList<string> LastCommand { get; private set; } = [];

    /// <summary>Something said to Dilo in the person's own words ("Dilo, bring up my email"). False if it couldn't be done.</summary>
    public async Task<bool> AskAsync(string words)
    {
        if (words.Trim().Length == 0) return false;
        if (_state != State.Idle) return false; // the talk key went down meanwhile: it has the floor
        _others++;
        try
        {
            _target = Native.ForegroundApp();
            if (await AskAiAsync(words, await ContextReader.ReadAsync(TimeSpan.FromMilliseconds(800))) == true) return true;
            _host.Pill.Message(_host.Ai is null ? "Turn on AI clean-up so Dilo can work that out." : "Dilo didn't get that. Say it another way.", 3);
            return false;
        }
        catch (Exception e)
        {
            Log.Write("ask", e);
            _host.Pill.Message("Something went wrong. Try again.", 3);
            return false;
        }
        finally { Rest(); }
    }

    /// <summary>
    /// Asks the AI what a request means, given the open windows, what's on the screen and the text at the cursor,
    /// and carries it out. True: done (or the person was told why not). False: it's words to type. Null: no answer.
    /// </summary>
    private static string NoAddresses(string text) =>
        text.Contains('@') ? System.Text.RegularExpressions.Regex.Replace(text, @"[^\s@<>()\[\],;:]+@[^\s@<>()\[\],;:]+\.[^\s@<>()\[\],;:]+", "").Replace("()", "").Replace("  ", " ").Trim(' ', '-', '–', '·') : text;

    private async Task<bool?> AskAiAsync(string said, WritingContext? context)
    {
        var settings = _host.Settings;
        if (_host.Ai is not { } ai) return null;
        var pill = _host.Pill;
        pill.Writing("Thinking");
        try
        {
            var sees = settings.AiSeesContext;
            // Window titles and the browser's account button carry e-mail addresses (whose inbox it is): those stay on this PC.
            var windows = Desk.Windows().Select(w => sees ? $"{w.App}: {NoAddresses(w.Title)}" : w.App).Distinct().ToList();
            var request = new CommandRequest(said, settings.Words.ToList(), windows, sees ? (await _host.Navigator.SeenAsync()).Select(NoAddresses).Where(n => n.Length > 0).ToList() : [],
                _target.Name, sees && context?.Title is { } title ? NoAddresses(title) : null, sees ? context?.TextBefore : null, sees ? context?.Selected : null, sees ? context?.TextAfter : null);
            string? answer;
            using (var limit = new CancellationTokenSource(TimeSpan.FromSeconds(7)))
                answer = await ai.CommandAsync(request, limit.Token).WaitAsync(limit.Token);
            // Only the shape of the answer: never the words (the log holds nothing that was said).
            Log.Write("ask", $"{said.Length} characters -> {string.Join(" | ", (answer ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(l => l.Split(' ')[0]))}");
            if (AiGuard.PlanIn(answer, said) is not { } plan) return null;
            if (plan.IsWords) return false;
            if (plan.Cannot is { } why)
            {
                pill.Message(why.Length > 0 ? why : "Dilo can't do that yet.", 4);
                return true;
            }
            var first = true;
            foreach (var line in plan.Lines)
            {
                var command = Commands.Parse(line, settings.Words, _host.Navigator.MarksShown, handsFree: true, switcher: _host.Navigator.SwitcherOpen, again: Repeatable);
                if (command.Kind == CommandKind.None) { if (first) return null; break; }
                if (!first)
                {
                    await Task.Delay(600); // the step before opens or loads something
                    _target = Native.ForegroundApp();
                    context = await ContextReader.ReadAsync(TimeSpan.FromMilliseconds(800));
                }
                await RunCommandAsync(command, context);
                first = false;
                if (_host.Navigator.Stopped) break; // it couldn't get there: what follows was meant for there
            }
            return true;
        }
        catch (Exception e) when (e is OperationCanceledException or TimeoutException or IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Log.Write("ask", e.GetType().Name + ": " + e.Message);
            return null;
        }
    }

    private void ShowReview(Typed typed, double seconds)
    {
        var pieces = Changes.Compare(typed.Heard, typed.Text);
        _host.Pill.Review(pieces, new Pill.ReviewActions(
            p => Alternatives.For(p, _host.Settings.Words),
            (index, words) => SwapAsync(index, words),
            AddWord,
            w => _host.Settings.Words.Contains(w, StringComparer.OrdinalIgnoreCase),
            () => { try { Clipboard.SetText(typed.Text); } catch (System.Runtime.InteropServices.COMException) { } }), seconds);
    }

    /// <summary>Changes one word of the dictation just typed, where it was typed. Null (and a message) if it can't.</summary>
    public async Task<IReadOnlyList<Piece>?> SwapAsync(int index, string words)
    {
        if (_last is not { } last || !Idle) return null;
        var pieces = Changes.Compare(last.Heard, last.Text);
        if (index < 0 || index >= pieces.Count) return null;
        var changed = Changes.Swap(pieces, index, words);
        var sent = (last.Lead ? " " : "") + TextCleanup.ForTyping(changed, last.SpaceAfter);

        var front = Native.ForegroundApp();
        if (front.Pid != last.Pid || last.Sent.Length > LongestToChange || last.Sent.Contains('\n'))
        {
            try { Clipboard.SetText(changed); } catch (System.Runtime.InteropServices.COMException) { }
            _host.Pill.Message("You've moved on from where it was typed, so the changed text is copied instead. Press Ctrl + V.", 4);
            return null;
        }
        await Typist.SelectBackAsync(last.Sent.Length);
        await Typist.TypeAsync(sent, _host.Settings.RestoreClipboard, canType: true);
        _last = last with { Text = changed, Sent = sent };
        LastText = changed;
        _host.History.SetText(last.HistoryKey, changed);
        // Learn from it: next time, what was heard there becomes what was picked.
        if (words.Length > 0)
        {
            Learning.Learn(_host.Settings.Learned, pieces[index].Heard is { Length: > 0 } h ? h : Changes.Words(pieces[index]), words);
            _host.SaveSettings();
            _host.Raise();
        }
        return Changes.Compare(last.Heard, changed);
    }

    // ---- Voice commands ----

    private (string Original, string Sent, string HistoryKey)? _undo;
    /// <summary>A deletion to put back: the text that went, how much stands in its place now, and the dictation before it.</summary>
    private (string Text, int Over, int Tail, uint Pid, Typed? Last)? _undoDelete;
    /// <summary>Set by a command that ran quietly and found nothing to act on, though it was a command for sure: what to tell the person.</summary>
    private string? _missed;
    /// <summary>With <see cref="_missed"/>: what was said could still have been words to type ("Delete the old files").</summary>
    private bool _missedWords;
    /// <summary>What was said for the delete just done, when it was "delete" and the words themselves: it could have been a sentence.</summary>
    private string? _readOut;
    /// <summary>They put such a delete back: said again, the same thing is typed.</summary>
    private (string Said, DateTime At)? _meantWords;

    /// <summary>Carries out a voice command instead of typing it. Public for CI checks.
    /// With <paramref name="quiet"/>, a command with nothing to act on returns false (and says nothing), so the words can be typed instead.</summary>
    /// <param name="quiet">Say nothing when the thing named isn't there, and return false: the caller has another way.</param>
    /// <param name="sure">It's a command for sure (the command key, hands-free), not words that might be typed instead.</param>
    public async Task<bool> RunCommandAsync(VoiceCommand command, WritingContext? context, bool quiet = false, bool sure = false)
    {
        var pill = _host.Pill;
        var front = Native.ForegroundApp();
        var last = _last is { } l && l.Pid == front.Pid && l.Sent.Length <= LongestToChange ? l : null;
        // Typed on by hand, or clicked elsewhere since: the last dictation isn't what stands before the cursor any more.
        var back = last is null ? 0 : Back(last, context) ?? -1;
        if (back < 0) last = null;
        if (command.Kind != CommandKind.Undo) _readOut = null;
        // Dilo is about to change the text itself: what's there afterwards isn't a correction made by hand.
        if (command.Kind is not (CommandKind.Navigate or CommandKind.None)) { _edits.Stop(); _watched = null; }
        if (command is { Kind: CommandKind.Navigate, Go: { } go })
        {
            if (go.Kind is NavKind.HandsFreeOn or NavKind.HandsFreeOff) { _host.SetHandsFree(go.Kind == NavKind.HandsFreeOn); return true; }
            if (go.Kind == NavKind.Type) { await WriteAsync(go.Target, go.ThenEnter); return true; }
            // The cursor may be somewhere else afterwards, so there's no last dictation to scratch or change.
            if (go.Kind is not (NavKind.ShowNumbers or NavKind.ShowGrid or NavKind.Hide)) { _last = null; _undo = null; _undoDelete = null; }
            var did = await _host.Navigator.RunAsync(go, orType: quiet && !sure, silent: quiet);
            // "More" or "again" right after means this once more.
            if (go is { Kind: NavKind.Scroll, Target: "stop" }) { } // the scroll it stopped can still be picked up again ("keep going")
            else if (did && go.Kind is NavKind.Scroll or NavKind.Keys or NavKind.Click) _done = (command, DateTime.UtcNow);
            else if (go.Kind is not (NavKind.ShowNumbers or NavKind.ShowGrid or NavKind.Hide or NavKind.Number)) _done = null;
            if (!did && quiet) _last = last;
            return did || !quiet;
        }
        if (command.Kind == CommandKind.Delete) return await DeletePartAsync(DeletePart.Parse(command.Instruction, bare: true), last, front.Pid, context, quiet);
        if (command.Kind == CommandKind.Mark)
        {
            if (_target.Elevated && !Native.SelfElevated()) { pill.Message("That app runs as administrator, so Dilo can't type in it.", 3); return true; }
            // It ends what's already there: "Are you coming. " becomes "Are you coming? ".
            // A box that only gives its whole text doesn't say where the cursor is: its end only counts right after a dictation.
            var there = context is { TextBefore: { Length: > 0 } b } && (context.AtCursor || last is not null && b.TrimEnd().EndsWith(last.Sent.TrimEnd(), StringComparison.Ordinal))
                ? b : last?.Sent ?? "";
            var tail = SpokenMarks.TailToReplace(there);
            var typed = TextCleanup.ForTyping(command.Instruction, _host.Settings.SpaceAfter);
            if (tail > 0) await Typist.SelectBackAsync(tail);
            await Typist.TypeAsync(typed, _host.Settings.RestoreClipboard, canType: true);
            // The last dictation can still be changed or scratched, mark and all.
            if (last is not null && there.EndsWith(last.Sent, StringComparison.Ordinal) && tail < last.Sent.Length)
            {
                var text = last.Text.TrimEnd(' ', '.', ',', '!', '?') + command.Instruction;
                _last = last with { Text = text, Sent = last.Sent[..^tail] + typed };
                LastText = text;
                _host.History.SetText(last.HistoryKey, text);
            }
            else _last = null;
            _undo = null; _undoDelete = null;
            pill.Done(command.Instruction, 0.9);
            return true;
        }
        var saidUndo = command.Kind == CommandKind.Undo;
        if (command.Kind == CommandKind.Undo)
        {
            if ((_undo is not null || _undoDelete is not null) && await UndoAsync()) return true;
            command = command with { Kind = CommandKind.ScratchThat }; // nothing rewritten: undo the dictation itself
        }
        if (command.Kind == CommandKind.ScratchThat)
        {
            if (!saidUndo && context?.Selected is { Length: > 0 } chosen)
            {
                // "Delete that" with something selected means the selection.
                Native.Send(Native.Key(0x08, false), Native.Key(0x08, true));
                _last = null;
                _undo = null;
                _undoDelete = (chosen, 0, 0, front.Pid, null);
                pill.Rewritten(() => _ = UndoAsync(), "Deleted");
                return true;
            }
            if (last is null) { if (quiet) return false; pill.Message("Nothing to scratch here.", 1.6); return true; }
            await Typist.SelectBackAsync(back);
            Native.Send(Native.Key(0x08, false), Native.Key(0x08, true)); // Backspace
            _host.History.Delete(last.HistoryKey);
            _last = null;
            _undo = null; _undoDelete = null;
            pill.Message("Scratched", 1.2);
            return true;
        }

        if (command.Kind == CommandKind.ClearAll)
        {
            if (!(!_target.Elevated || Native.SelfElevated())) { pill.Message("That app runs as administrator, so Dilo can't clear it.", 3); return true; }
            // Ctrl + A, Backspace anywhere but in a text box selects and removes other things: mail, slides, layers.
            if (context is { IsTextBox: false }) { if (quiet) return false; pill.Message("Click in the box to clear first.", 3); return true; }
            await Typist.ClearAllAsync();
            _last = null;
            _undo = null; _undoDelete = null;
            pill.Message("Cleared. Ctrl + Z brings it back in most apps.", 2.5);
            return true;
        }

        if (command.Kind is CommandKind.Enter or CommandKind.Tab)
        {
            var name = command.Kind == CommandKind.Enter ? "Enter" : "Tab";
            if (!(!_target.Elevated || Native.SelfElevated())) { pill.Message($"That app runs as administrator, so Dilo can't press {name} in it.", 3); return true; }
            if (command.Kind == CommandKind.Enter) await Typist.PressEnterAsync();
            else await Typist.PressTabAsync();
            _last = null;
            _undo = null; _undoDelete = null;
            pill.Done(name, 0.9);
            return true;
        }

        var ai = _host.Ai;
        if (ai is null)
        {
            if (quiet) return false;
            pill.Message("Turn on AI clean-up in Dilo to use commands like “make it more formal”.", 3.5);
            return true;
        }
        var selected = context?.Selected;
        string target;
        if (!string.IsNullOrWhiteSpace(selected)) target = selected;
        else if (last is not null && DateTime.UtcNow - last.At < TimeSpan.FromMinutes(10)) target = last.Text;
        else
        {
            if (quiet) return false;
            pill.Message("Select the text first (or dictate it), then say what to do with it.", 3.5);
            return true;
        }

        pill.Writing("Rewriting");
        string? result;
        using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(25)))
        {
            try
            {
                var answer = await ai.RewriteAsync(new RewriteRequest(target, command.Instruction,
                    _host.Settings.AiSeesContext ? front.Name : null, _host.Settings.AiSeesContext ? context?.Title : null), cts.Token);
                // "Make it a priority to call the client tomorrow." is the next sentence, not an instruction: typed.
                if (AiGuard.RewriteIsWords(answer) && string.IsNullOrWhiteSpace(selected)) return false;
                result = AiGuard.AcceptRewrite(target, answer);
            }
            catch (OperationCanceledException) { result = null; }
        }
        if (result is null)
        {
            pill.Message($"{ai.Name} didn't rewrite it{(ai.Problem is { } p ? ": " + p : ".")}", 3.5);
            return true;
        }

        var settings = _host.Settings;
        var fromSelection = !string.IsNullOrWhiteSpace(selected);
        if (result.Length == 0)
        {
            // Asked to delete it all.
            if (!fromSelection) await Typist.SelectBackAsync(back);
            Native.Send(Native.Key(0x08, false), Native.Key(0x08, true));
            if (!fromSelection) _host.History.Delete(last!.HistoryKey);
            _last = null;
            _undo = null; _undoDelete = null;
            pill.Message("Deleted", 1.2);
            return true;
        }
        string sent;
        if (fromSelection)
        {
            sent = result; // the selection is still there: typing replaces it
        }
        else
        {
            await Typist.SelectBackAsync(back);
            sent = (last!.Lead ? " " : "") + TextCleanup.ForTyping(result, last.SpaceAfter);
        }
        await Typist.TypeAsync(sent, settings.RestoreClipboard, canType: true);

        string key;
        if (!fromSelection && last is not null)
        {
            key = last.HistoryKey;
            _host.History.SetText(key, result);
            _undo = (last.Sent, sent, key); _undoDelete = null;
        }
        else
        {
            key = Guid.NewGuid().ToString("N");
            if (settings.KeepHistory)
                _host.History.Add(new global::Dilo.Core.Storage.Dictation(DateTimeOffset.Now, result, front.Name, "", 0, 0,
                    Heard: target, FixedBy: $"{ai.Name}: {command.Instruction}", Id: key));
            _undo = (target, sent, key); _undoDelete = null;
        }
        _last = new Typed(result, result, sent, front.Pid, key, settings.SpaceAfter);
        LastText = result;
        pill.Rewritten(() => _ = UndoAsync());
        return true;
    }

    /// <summary>Takes out just the part named, in the box itself: marks it back from the cursor, checks it's the right text, then replaces it.</summary>
    private async Task<bool> DeletePartAsync(DeletePart? part, Typed? last, uint pid, WritingContext? context, bool quiet)
    {
        var pill = _host.Pill;
        if (part is null) return false;
        if (_target.Elevated && !Native.SelfElevated()) { pill.Message("That app runs as administrator, so Dilo can't delete in it.", 3); return true; }
        var sent = last?.Sent ?? "";
        var before = context?.TextBefore ?? "";
        var selected = context?.Selected ?? "";
        // A box that only gives its whole text doesn't say where the cursor is; right after a dictation, it's at the end.
        if (context?.TextBefore is null || !context.AtCursor && (sent.Length == 0 || !before.TrimEnd().EndsWith(sent.TrimEnd(), StringComparison.Ordinal))) before = sent;
        var after = context is { AtCursor: true, TextBefore: not null } ? context.TextAfter ?? "" : "";
        var dictation = sent.Trim().Length > 0 ? before.LastIndexOf(sent.Trim(), StringComparison.Ordinal) : -1;
        var all = before + selected + after;
        if (part.Remove(before, selected, after, Math.Max(0, dictation)) is not { } cut) return NotThere();
        var goes = all[cut.Start..cut.End];
        if (goes.Length == 0) return NotThere();

        // To the end of the stretch, mark it back to its start, and replace it. Nothing else is touched or retyped.
        var cursor = before.Length + selected.Length;
        if (selected.Length > 0) await Typist.MoveAsync(1, right: true); // lets go of the selection, at its end
        // How far the cursor is after the stretch (or, below zero, before it), to put it back where it was.
        var tail = cut.End <= cursor ? Presses(all[cut.End..cursor]) : cut.Start >= cursor ? -Presses(all[cursor..cut.Start]) : 0;
        if (cut.End > cursor) await Typist.MoveAsync(Presses(all[cursor..cut.End]), right: true);
        else await Typist.MoveAsync(tail, right: false);
        await Typist.SelectBackAsync(Presses(goes));
        await Task.Delay(60);
        // Never delete the wrong thing: if the app can say what's marked, it has to be what was meant.
        // A busy app takes a moment to get through the key presses: look again before giving up.
        string? marked = null;
        for (var look = 0; look < 6; look++)
        {
            marked = (await ContextReader.ReadAsync(TimeSpan.FromMilliseconds(800)))?.Selected;
            if (marked is not null && Letters(marked) == Letters(goes)) break;
            await Task.Delay(150);
        }
        // A box that said what was before the cursor a moment ago can say what's marked: silence now means nothing got marked (or it's too slow to trust).
        var canSay = context is { AtCursor: true, TextBefore: not null };
        if (marked is null ? canSay && Letters(goes).Length > 0 : Letters(marked) != Letters(goes))
        {
            Log.Write("delete", $"marked {marked?.Length ?? 0} characters, meant {goes.Length}");
            Native.Send(Native.Key(0x27, false), Native.Key(0x27, true)); // Right: unmarks, at the end of the stretch
            await Task.Delay(30);
            // And back to where the cursor was, so the next words don't land in the middle of the text.
            if (cut.End > cursor) await Typist.MoveAsync(Presses(all[cursor..cut.End]), right: false);
            else await Typist.MoveAsync(tail, right: true);
            pill.Message("Dilo couldn't mark exactly that part, so nothing was changed.", 3);
            return true;
        }
        if (cut.Insert.Length == 0) Native.Send(Native.Key(0x08, false), Native.Key(0x08, true));
        else await Typist.TypeAsync(cut.Insert, _host.Settings.RestoreClipboard, canType: true);
        // Back to where the cursor was.
        if (tail > 0) await Typist.MoveAsync(tail, right: true);
        else if (tail < 0) await Typist.MoveAsync(-tail + Presses(cut.Insert), right: false);

        // What's left of the last dictation can still be changed or scratched.
        _undo = null;
        _undoDelete = (goes, Presses(cut.Insert), tail, pid, last);
        if (last is not null && selected.Length == 0 && dictation >= 0 && cut.Start > dictation && cut.End <= before.Length
            && (before[..cut.Start] + cut.Insert + before[cut.End..])[dictation..] is { } left && left.Trim().Length > 0)
        {
            _last = last with { Heard = left.Trim(), Text = left.Trim(), Sent = left, Lead = false };
            LastText = left.Trim();
            _host.History.SetText(last.HistoryKey, left.Trim());
        }
        else _last = null;
        pill.Rewritten(() => _ = UndoAsync(), part.Replaces ? "Replaced" : "Deleted");
        return true;

        bool NotThere()
        {
            // Words that were named and aren't there at all ("delete everything from Tuesday to Sunday", said to a
            // colleague) are a sentence to type. A count, or words of which some are there, is a command that missed.
            var message = part.IsSelection ? "Nothing is highlighted here, as far as Dilo can see."
                : all.Trim().Length == 0 ? "Dilo can't see any text here to change."
                : part.CountsUnits ? "There isn't that much here to delete."
                : part.Describes ? $"Dilo didn't find a part about “{Brief(part.Words)}” here, so nothing was changed."
                : part.Words.Length > 0 ? $"Dilo didn't find “{Brief(part.Words)}” here, so nothing was changed."
                : "Dilo didn't find those words here, so nothing was changed.";
            if (quiet)
            {
                // A few words after "delete", with text here to delete from: a correction that missed, far more often than a sentence.
                var miss = part.Missed(all);
                if (miss != DeletePart.Miss.Words) _missed = message;
                _missedWords = miss == DeletePart.Miss.Perhaps;
                return false;
            }
            pill.Message(message, 3);
            return true;
        }
    }

    private static string Brief(string words) => words.Length > 40 ? words[..38].TrimEnd() + "…" : words;

    /// <summary>How many Shift + Left presses mark the last dictation, or null when it's no longer what stands just before the cursor.
    /// An app that doesn't say what's before the cursor is taken at its word, as before.</summary>
    private static int? Back(Typed last, WritingContext? context)
    {
        if (context is not { AtCursor: true, TextBefore: { Length: > 0 } before }) return Presses(last.Sent);
        if (before.EndsWith(last.Sent, StringComparison.Ordinal)) return Presses(last.Sent);
        // Some boxes drop the space left after a dictation, or keep it as another kind of space.
        var sent = last.Sent.TrimEnd();
        var there = before.TrimEnd();
        if (sent.Length > 0 && Letters(sent).Length > 0 && Letters(there).EndsWith(Letters(sent), StringComparison.Ordinal))
            return Presses(sent) + (before.Length - there.Length);
        return null;
    }

    private static string Letters(string s) => new(s.Where(char.IsLetterOrDigit).ToArray());

    /// <summary>How many times Shift + Left goes over it: an emoji is one step.</summary>
    private static int Presses(string s) => new System.Globalization.StringInfo(s).LengthInTextElements;

    /// <summary>Puts back what was there before the last rewrite or deletion.</summary>
    public async Task<bool> UndoAsync()
    {
        if (_undoDelete is { } gone)
        {
            if (Native.ForegroundApp().Pid != gone.Pid) return false;
            // To the end of what was put in its place, from wherever the cursor was left.
            if (gone.Tail > 0) await Typist.MoveAsync(gone.Tail, right: false);
            else if (gone.Tail < 0) await Typist.MoveAsync(-gone.Tail + gone.Over, right: true);
            if (gone.Over > 0) await Typist.SelectBackAsync(gone.Over);
            await Typist.TypeAsync(gone.Text, _host.Settings.RestoreClipboard, canType: true);
            if (gone.Tail > 0) await Typist.MoveAsync(gone.Tail, right: true);
            else if (gone.Tail < 0) await Typist.MoveAsync(-gone.Tail + Presses(gone.Text), right: false);
            _last = gone.Last;
            if (gone.Last is { } was) { LastText = was.Text; _host.History.SetText(was.HistoryKey, was.Text); }
            _undo = null; _undoDelete = null;
            // If that wasn't a delete at all but a sentence to write, saying it once more writes it.
            if (_readOut is { } said)
            {
                _meantWords = (said, DateTime.UtcNow);
                _readOut = null;
                _host.Pill.Message("Put back. If you meant to write that, say it again and Dilo types it.", 4);
            }
            else _host.Pill.Message("Put back", 1.2);
            return true;
        }
        if (_undo is not { } undo || _last is not { } last || Native.ForegroundApp().Pid != last.Pid) return false;
        await Typist.SelectBackAsync(undo.Sent.Length);
        await Typist.TypeAsync(undo.Original, _host.Settings.RestoreClipboard, canType: true);
        var text = undo.Original.TrimEnd();
        _host.History.SetText(undo.HistoryKey, text);
        _last = last with { Heard = text, Text = text, Sent = undo.Original };
        LastText = text;
        _undo = null; _undoDelete = null;
        _host.Pill.Message("Put back", 1.2);
        return true;
    }

    private void AddWord(string word)
    {
        if (!_host.Settings.Words.Contains(word, StringComparer.OrdinalIgnoreCase)) _host.Settings.Words.Add(word);
        _host.SaveSettings();
        _host.Raise();
    }

    /// <summary>Drops the dictation in progress (Esc, a Windows shortcut, or quitting).</summary>
    public void Cancel(string? say = null)
    {
        if (_state != State.Listening) return;
        _limit.Stop();
        _peek.Stop();
        _host.Hook.TapOver();
        var source = _source;
        _source = null;
        try { source?.Stop(); source?.Dispose(); }
        catch (Exception e) { Log.Write("microphone", e); }
        DropHeldMarks(); // or a number dictated next would click one
        _session?.Dispose();
        _session = null;
        _draft = null;
        _state = State.Idle;
        if (say is null) _host.Pill.HideNow(); else _host.Pill.Message(say, 1);
    }
}
