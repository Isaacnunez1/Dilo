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

    public bool Idle => _state == State.Idle;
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
        host.Hook.Up += () => _ = OnUpAsync();
        host.Hook.Spoiled += () => Cancel();
        host.Hook.Escape += () => Cancel("Cancelled");
        _limit.Interval = Longest;
        _limit.Tick += (_, _) => { _limit.Stop(); _ = OnUpAsync(); };
        _peek.Tick += (_, _) => _session?.Peek();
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

        var settings = _host.Settings;
        _target = Native.ForegroundApp();
        var ai = _host.Ai;
        // Read what's already written (and any selected text, for voice commands) while the person talks.
        var sees = ai is not null && settings.AiSeesContext;
        _context = sees || settings.VoiceCommands ? ContextReader.ReadAsync(TimeSpan.FromMilliseconds(800)) : null;
        var app = settings.AiSeesContext ? _target.Name : null;
        var context = _context;
        var draft = new LiveDraft(_polisher, settings.Words.ToList(), ai, r =>
        {
            var c = sees && context is { IsCompletedSuccessfully: true } ? context.Result : null;
            return r with { App = app, WindowTitle = c?.Title, TextBefore = c?.TextBefore };
        }, settings.Learned.ToList());

        var session = _host.Listener.Start();
        var source = _makeSource(settings);
        source.Samples += s => session.Add(s);
        source.Level += pill.SetLevel;
        LiveUpdates = 0;
        session.Progress += words =>
        {
            // A closing "enter" (or what the engine made of it) is a command, not words for the AI.
            draft.Update(_host.Settings.VoiceCommands ? Commands.BeforeEnter(words.Done, _host.Settings.Words) ?? words.Done : words.Done);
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
        if (settings.Sounds) Sounds.Start();
        pill.Listening();
    }

    /// <summary>The words so far in the pill: cleaned-up phrases, then the rest as heard, then a guess at what's still being said.</summary>
    private void ShowLive(LiveSession session, LiveDraft draft)
    {
        if (!ReferenceEquals(session, _session)) return;
        var words = session.Words;
        var (heard, polished) = draft.SoFar;
        var done = words.Done.StartsWith(heard, StringComparison.Ordinal) && heard.Length > 0
            ? (polished + " " + words.Done[heard.Length..].Trim()).Trim()
            : words.Done;
        done = SoundAlike.Apply(done, _host.Settings.Words).Text;
        LiveUpdates++;
        _host.Pill.SetLive(done, words.Partial);
    }

    private async Task OnUpAsync()
    {
        if (_state != State.Listening || _session is not { } session || _draft is not { } draft) return;
        _limit.Stop();
        _peek.Stop();
        _source?.Stop();
        _source?.Dispose();
        _source = null;
        _session = null;
        _draft = null;
        _state = State.Writing;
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
                pill.Message("Didn't catch that", 1.6);
                return;
            }

            var context = _context is { } c ? await c : null;
            var command = settings.VoiceCommands ? Commands.Parse(heard.Text, settings.Words) : VoiceCommand.None;
            if (command.Kind != CommandKind.None)
            {
                await RunCommandAsync(command, context);
                return;
            }

            var ai = _host.Ai;
            if (ai is not null) pill.Writing("Polishing");
            // Judged on what was heard: the AI might "fix" a misheard enter into something else.
            var beforeEnter = settings.VoiceCommands ? Commands.BeforeEnter(heard.Text, settings.Words) : null;
            var polished = await draft.FinishAsync(beforeEnter ?? heard.Text, TimeSpan.FromSeconds(Math.Clamp(settings.AiWaitSeconds, 1, 15)));
            LastPolished = polished;
            if (settings.VoiceCommands && polished.Command is { } instruction && heard.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length <= 14)
            {
                // The AI judged the whole dictation an instruction to Dilo (a misheard command, or one in other words).
                var asCommand = Commands.Parse(instruction) is { Kind: not CommandKind.None } known ? known : new VoiceCommand(CommandKind.Rewrite, instruction);
                if (await RunCommandAsync(asCommand, context, quiet: true)) return;
                // Nothing for it to act on here: type the words after all.
            }
            if (polished.AiProblem is { } problem) _host.ReportAiProblem(problem);
            else if (ai is not null) _host.ReportAiProblem(null);

            var thenEnter = beforeEnter is not null;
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
            var lead = TextCleanup.NeedsSpaceBefore(context?.TextBefore, text);
            if (lead) text = " " + text;
            // Windows won't let an ordinary app type into one running as administrator (Afina, for one).
            var canType = !_target.Elevated || Native.SelfElevated();
            var outcome = text.Length == 0 && thenEnter ? Typist.Outcome.Typed : await Typist.TypeAsync(text, settings.RestoreClipboard, canType);
            if (thenEnter && outcome == Typist.Outcome.Typed)
            {
                await Typist.PressEnterAsync();
                // Sent: nothing is left to change or scratch.
                LastText = polished.Text;
                _last = null;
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
                _last = new Typed(polished.Heard, polished.Text, text, _target.Pid, key, settings.SpaceAfter, lead);
                if (settings.ReviewAfter) ShowReview(_last, polished.Changed ? 2.5 : 1.5);
                else pill.Done();
            }
            Finished?.Invoke(heard);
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
        if (_last is not { } last || _state != State.Idle) return null;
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

    /// <summary>Carries out a voice command instead of typing it. Public for CI checks.
    /// With <paramref name="quiet"/>, a command with nothing to act on returns false (and says nothing), so the words can be typed instead.</summary>
    public async Task<bool> RunCommandAsync(VoiceCommand command, WritingContext? context, bool quiet = false)
    {
        var pill = _host.Pill;
        var front = Native.ForegroundApp();
        var last = _last is { } l && l.Pid == front.Pid && l.Sent.Length <= LongestToChange ? l : null;
        if (command.Kind == CommandKind.Undo)
        {
            if (_undo is not null && await UndoAsync()) return true;
            command = command with { Kind = CommandKind.ScratchThat }; // nothing rewritten: undo the dictation itself
        }
        if (command.Kind == CommandKind.ScratchThat)
        {
            if (last is null) { if (quiet) return false; pill.Message("Nothing to scratch here.", 1.6); return true; }
            await Typist.SelectBackAsync(last.Sent.Length);
            Native.Send(Native.Key(0x08, false), Native.Key(0x08, true)); // Backspace
            _host.History.Delete(last.HistoryKey);
            _last = null;
            _undo = null;
            pill.Message("Scratched", 1.2);
            return true;
        }

        if (command.Kind == CommandKind.ClearAll)
        {
            if (!(!_target.Elevated || Native.SelfElevated())) { pill.Message("That app runs as administrator, so Dilo can't clear it.", 3); return true; }
            await Typist.ClearAllAsync();
            _last = null;
            _undo = null;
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
            _undo = null;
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
            if (!fromSelection) await Typist.SelectBackAsync(last!.Sent.Length);
            Native.Send(Native.Key(0x08, false), Native.Key(0x08, true));
            if (!fromSelection) _host.History.Delete(last!.HistoryKey);
            _last = null;
            _undo = null;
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
            await Typist.SelectBackAsync(last!.Sent.Length);
            sent = (last.Lead ? " " : "") + TextCleanup.ForTyping(result, last.SpaceAfter);
        }
        await Typist.TypeAsync(sent, settings.RestoreClipboard, canType: true);

        string key;
        if (!fromSelection && last is not null)
        {
            key = last.HistoryKey;
            _host.History.SetText(key, result);
            _undo = (last.Sent, sent, key);
        }
        else
        {
            key = Guid.NewGuid().ToString("N");
            if (settings.KeepHistory)
                _host.History.Add(new global::Dilo.Core.Storage.Dictation(DateTimeOffset.Now, result, front.Name, "", 0, 0,
                    Heard: target, FixedBy: $"{ai.Name}: {command.Instruction}", Id: key));
            _undo = (target, sent, key);
        }
        _last = new Typed(result, result, sent, front.Pid, key, settings.SpaceAfter);
        LastText = result;
        pill.Rewritten(() => _ = UndoAsync());
        return true;
    }

    /// <summary>Puts back what was there before the last rewrite.</summary>
    public async Task<bool> UndoAsync()
    {
        if (_undo is not { } undo || _last is not { } last || Native.ForegroundApp().Pid != last.Pid) return false;
        await Typist.SelectBackAsync(undo.Sent.Length);
        await Typist.TypeAsync(undo.Original, _host.Settings.RestoreClipboard, canType: true);
        var text = undo.Original.TrimEnd();
        _host.History.SetText(undo.HistoryKey, text);
        _last = last with { Heard = text, Text = text, Sent = undo.Original };
        LastText = text;
        _undo = null;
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
        _source?.Stop();
        _source?.Dispose();
        _source = null;
        _session?.Dispose();
        _session = null;
        _draft = null;
        _state = State.Idle;
        if (say is null) _host.Pill.HideNow(); else _host.Pill.Message(say, 1);
    }
}
