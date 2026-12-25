using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Dilo.App.Dictation;
using Dilo.App.Platform;
using Dilo.App.Views;
using Dilo.Core.Audio;
using Dilo.Core.Speech;
using Dilo.Core.Storage;
using static Dilo.App.Platform.Native;

namespace Dilo.App.Checks;

/// <summary>
/// Checks CI runs on a real Windows, with the published Dilo.exe:
///   --check-hear --engine ID --engines DIR --wav FILE --expect WORD --result FILE
///       loads the engine and hears a recording the way a dictation does (phrase by phrase).
///   --check-dictation --engine ID --engines DIR --wav FILE --expect WORD --result FILE
///       the whole thing: a window with a text box, Ctrl + Win pressed by SendInput, the recording played as the
///       microphone, keys let go, and the text must be typed into the box, with the clipboard put back,
///       the Start menu kept shut, and Esc cancelling a second dictation.
///   --screenshots DIR [--engines DIR]: pictures of the window and the pill, for review.
///   --check-navigation --engine ID --engines DIR --browser EXE --page FILE --wav FILE --pictures DIR --result FILE
///       getting around by voice in a real browser: click by name, numbers, scrolling, tabs, windows, a chat; then
///       hands-free with spoken commands played as the microphone.
/// Each writes what it found to the result file and exits with 0 only when everything passed.
/// </summary>
internal static class SelfChecks
{
    public static bool Wants(string[] args) => args.Any(a => a is "--check-hear" or "--check-dictation" or "--check-navigation" or "--screenshots");

    public static async Task RunAsync(string[] args)
    {
        var result = Arg(args, "--result") ?? Path.Combine(Path.GetTempPath(), "dilo-check.txt");
        var lines = new List<string>();
        var ok = false;
        // What's been found so far is written as it goes: if a check never ends, the file says how far it got.
        // From a thread of its own, so it still says so when the window's thread is the one that's stuck.
        var beat = DateTime.UtcNow;
        var pulse = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        pulse.Tick += (_, _) => beat = DateTime.UtcNow;
        pulse.Start();
        using var progress = new System.Threading.Timer(_ =>
        {
            try
            {
                var stuck = (DateTime.UtcNow - beat).TotalSeconds;
                File.WriteAllLines(result, lines.ToArray().Append(stuck > 5 ? $"(still going; Dilo's window thread hasn't answered for {stuck:0} s; doing: {Doing})" : $"(still going; doing: {Doing})"));
            }
            catch (Exception e) when (e is IOException or InvalidOperationException or ArgumentException) { }
        }, null, 2000, 2000);
        try
        {
            if (args.Contains("--check-hear")) ok = await HearAsync(args, lines);
            else if (args.Contains("--check-dictation")) ok = await DictationAsync(args, lines);
            else if (args.Contains("--check-navigation")) ok = await NavigationAsync(args, lines);
            else if (args.Contains("--screenshots")) ok = await ScreenshotsAsync(args, lines);
        }
        catch (Exception e)
        {
            lines.Add("FAILED with " + e);
        }
        progress.Change(Timeout.Infinite, Timeout.Infinite);
        pulse.Stop();
        lines.Add(ok ? "RESULT: passed" : "RESULT: FAILED");
        File.WriteAllLines(result, lines);
        DiloHost.Current?.Dispose();
        Application.Current.Shutdown(ok ? 0 : 1);
    }

    /// <summary>What the check is in the middle of, for when it never comes back from it.</summary>
    private static volatile string Doing = "starting";

    private static string? Arg(string[] args, string name)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    private static string Need(string[] args, string name) => Arg(args, name) ?? throw new ArgumentException($"{name} is needed");

    private static async Task<bool> HearAsync(string[] args, List<string> lines)
    {
        var engine = Engines.Find(Need(args, "--engine")) ?? throw new ArgumentException("unknown engine");
        var store = new EngineStore(Need(args, "--engines"));
        var expect = Need(args, "--expect").ToLowerInvariant();
        var samples = Wav.Read16k(Need(args, "--wav"));

        var watch = System.Diagnostics.Stopwatch.StartNew();
        using var listener = new Listener(AppInfo.SileroPath);
        await Task.Run(() => listener.Use(engine, store.FolderOf(engine)));
        lines.Add($"{engine.Name}: loaded in {watch.Elapsed.TotalSeconds:0.0} s on {Environment.ProcessorCount} cores, {Transcriber.DefaultThreads()} threads");

        // Like a dictation: 40 ms chunks; the time that counts is from "let go" to text.
        using var session = listener.Start();
        foreach (var chunk in samples.Chunk(640)) session.Add(chunk);
        watch.Restart();
        var heard = await session.FinishAsync();
        lines.Add($"{samples.Length / 16000.0:0.0} s of talk; text {watch.Elapsed.TotalSeconds:0.00} s after letting go (engine total {heard.Transcription?.Took.TotalSeconds:0.00} s)");
        lines.Add("Heard: " + heard.Text);
        var ok = heard.Text.ToLowerInvariant().Contains(expect);
        lines.Add(ok ? $"'{expect}' was heard" : $"'{expect}' was NOT heard");
        return ok;
    }

    private static async Task<bool> DictationAsync(string[] args, List<string> lines)
    {
        var engine = Engines.Find(Need(args, "--engine")) ?? throw new ArgumentException("unknown engine");
        var wav = Need(args, "--wav");
        var expect = Need(args, "--expect").ToLowerInvariant();
        var host = new DiloHost(Need(args, "--engines"), _ => new RecordingSource(wav), tray: false);
        host.Dictation.TipsOn = false;
        host.Settings.Sounds = false;
        host.Settings.TalkKey = TalkKey.CtrlWin;
        host.Hook.Shortcut = host.Settings.Shortcut;
        host.Hook.AcceptInjected = true;
        await host.LoadAsync(engine);
        if (!host.Listener.Ready) { lines.Add("The engine didn't load: " + host.EngineProblem); return false; }

        // A plain window with a text box, in front, like someone about to write.
        var box = new TextBox { FontSize = 16, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap };
        var window = new Window { Title = "Dilo dictation check", Width = 700, Height = 300, Content = box, WindowStartupLocation = WindowStartupLocation.CenterScreen, Topmost = true };
        window.Show();
        window.Activate();
        box.Focus();
        await Task.Delay(800);
        Clipboard.SetText("what I had copied");
        lines.Add($"In front before: {ForegroundApp().Name}");

        // 1. Hold Ctrl + Win while the recording plays, then let go.
        SendKeys((VK_LCONTROL, false), (VK_LWIN, false));
        await Task.Delay(300);
        var source = host.Dictation.LastSource as RecordingSource;
        if (source is null) { lines.Add("Pressing Ctrl + Win didn't start a dictation."); return false; }
        lines.Add("Ctrl + Win started a dictation");
        await source.Finished;
        await Task.Delay(400);
        var letGo = DateTime.UtcNow;
        SendKeys((VK_LWIN, true), (VK_LCONTROL, true));

        for (var i = 0; i < 300 && box.Text.Length == 0; i++) await Task.Delay(100);
        var typedAfter = DateTime.UtcNow - letGo;
        lines.Add($"Typed into the box {typedAfter.TotalSeconds:0.00} s after letting go: {box.Text}");
        var heardIt = box.Text.ToLowerInvariant().Contains(expect);
        lines.Add(heardIt ? $"'{expect}' is in the box" : $"'{expect}' is NOT in the box");

        await Task.Delay(1200);
        var clip = Clipboard.ContainsText() ? Clipboard.GetText() : "(no text)";
        var restored = clip == "what I had copied";
        lines.Add(restored ? "The clipboard was put back" : $"The clipboard was NOT put back: {clip}");
        var front = ForegroundApp().Name;
        var startShut = window.IsActive;
        lines.Add(startShut ? $"The Start menu stayed shut (in front: {front})" : $"Something else came to the front: {front}");
        var history = host.History.Items.FirstOrDefault()?.Text == host.Dictation.LastText;
        lines.Add(history ? "It's in recent dictations" : "It's NOT in recent dictations");
        var live = host.Dictation.LiveUpdates;
        var reviewing = host.Pill.Reviewing;
        lines.Add($"Words shown while talking: {live} updates; after typing the small review pill is up: {reviewing}");
        var liveOk = live >= 2 && reviewing;

        // 2. Esc while holding cancels: nothing more is typed.
        window.Activate();
        box.Focus();
        var before = box.Text;
        SendKeys((VK_LCONTROL, false), (VK_LWIN, false));
        await Task.Delay(1500);
        SendKeys((VK_ESCAPE, false), (VK_ESCAPE, true));
        await Task.Delay(200);
        SendKeys((VK_LWIN, true), (VK_LCONTROL, true));
        await Task.Delay(2500);
        var cancelled = box.Text == before && window.IsActive;
        lines.Add(cancelled ? "Esc cancelled the second dictation" : $"Esc did NOT cancel: {box.Text}");

        // 3. Recording an own shortcut: Right Ctrl + Shift + F9, pressed and let go together.
        Dilo.Core.Input.Shortcut? recorded = null;
        host.Hook.Record(s => recorded = s);
        SendKeys((VK_RCONTROL, false), (VK_LSHIFT, false), (VK_F8 + 1, false));
        await Task.Delay(150);
        SendKeys(((ushort)(VK_F8 + 1), true), (VK_LSHIFT, true), (VK_RCONTROL, true));
        for (var i = 0; i < 30 && recorded is null; i++) await Task.Delay(100);
        var recordedOk = recorded?.Name == "Ctrl + Shift + F9";
        lines.Add(recordedOk ? "Recording a shortcut gave Ctrl + Shift + F9" : $"Recording a shortcut gave: {recorded?.Name ?? "nothing"}");

        // 4. Dictating with an own shortcut, Ctrl + Space: Space must not reach the box.
        Doing = "4: setting Ctrl + Space";
        host.SetTalkKey(TalkKey.Custom, new Dilo.Core.Input.Shortcut(Dilo.Core.Input.Keys.Ctrl, Dilo.Core.Input.Keys.Space));
        window.Activate();
        box.Focus();
        before = box.Text;
        var last = host.Dictation.LastSource;
        Doing = "4: pressing Ctrl + Space";
        SendKeys((VK_LCONTROL, false), (0x20, false));
        Doing = "4: holding";
        await Task.Delay(300);
        var own = host.Dictation.LastSource as RecordingSource;
        var ownStarted = own is not null && !ReferenceEquals(own, last);
        if (ownStarted)
        {
            SendKeys((0x20, false)); // a held key repeats
            Doing = "4: talking";
            await own!.Finished;
            await Task.Delay(400);
        }
        Doing = "4: letting go";
        SendKeys((0x20, true), (VK_LCONTROL, true));
        Doing = "4: waiting for the words";
        for (var i = 0; i < 300 && box.Text == before; i++) await Task.Delay(100);
        var added = box.Text[before.Length..];
        var ownOk = ownStarted && added.ToLowerInvariant().Contains(expect) && !added.StartsWith(' ') && window.IsActive;
        lines.Add(ownOk ? $"Ctrl + Space dictated: {added}" : $"Ctrl + Space did NOT work (started: {ownStarted}): '{added}'");

        // 4a. With an administrator's app in front Windows hides the keys from Dilo and only tells it of a hot key:
        // pressed once it listens, let go it still listens, pressed again it writes. (Keys Dilo's hook doesn't see.)
        Doing = "4a: the shortcut as a hot key";
        for (var i = 0; i < 100 && !host.Dictation.Idle; i++) await Task.Delay(100); // the dictation before this one is done with
        await Task.Delay(500);
        host.Hook.AcceptInjected = false;
        host.Hook.TapAnywhere = true;
        window.Activate();
        box.Focus();
        before = box.Text;
        last = host.Dictation.LastSource;
        SendKeys((VK_LCONTROL, false), (0x20, false));
        await Task.Delay(400);
        SendKeys((0x20, true), (VK_LCONTROL, true));
        await Task.Delay(500);
        var tapSource = host.Dictation.LastSource as RecordingSource;
        var tapStarted = tapSource is not null && !ReferenceEquals(tapSource, last) && host.Dictation.Listening && host.Hook.Tapped is not null;
        if (tapStarted) await Task.WhenAny(tapSource!.Finished, Task.Delay(30000));
        await Task.Delay(400);
        SendKeys((VK_LCONTROL, false), (0x20, false));
        await Task.Delay(150);
        SendKeys((0x20, true), (VK_LCONTROL, true));
        for (var i = 0; i < 300 && box.Text == before; i++) await Task.Delay(100);
        added = box.Text[before.Length..];
        var tapOk = tapStarted && added.ToLowerInvariant().Contains(expect) && !added.Contains("  ") && host.Hook.Tapped is null;
        lines.Add(tapOk ? $"Pressed once and once more, as over an administrator's app, Ctrl + Space dictated: {added}"
            : $"The shortcut as a hot key did NOT work (started: {tapStarted}, still tapped: {host.Hook.Tapped is not null}): '{added}'");
        host.Hook.TapAnywhere = false;
        host.Hook.AcceptInjected = true;
        for (var i = 0; i < 100 && !host.Dictation.Idle; i++) await Task.Delay(100);
        await Task.Delay(600);

        // 4c. A saved phrase: said on its own it's typed as saved; inside a sentence the words are words. And the week's count goes up.
        Doing = "4c: a saved phrase";
        host.Settings.Snippets.Add(new Dilo.Core.Text.Snippet("calendar link", "https://cal.example/me?slot=30"));
        var countedBefore = host.Tally.Summary().AllWords;
        box.Text = "";
        box.Focus();
        await host.Dictation.WriteAsync("My calendar link.", enter: false, commandsToo: true);
        for (var i = 0; i < 40 && box.Text.Length == 0; i++) await Task.Delay(100);
        var phraseTyped = box.Text;
        box.Text = "";
        await host.Dictation.WriteAsync("I will put the calendar link in the notes tomorrow.", enter: false, commandsToo: true);
        for (var i = 0; i < 150 && box.Text.Length == 0; i++) await Task.Delay(100);
        var snippetOk = phraseTyped == "https://cal.example/me?slot=30" && box.Text.Length > 20 && !box.Text.Contains("cal.example") && host.Tally.Summary().AllWords > countedBefore;
        lines.Add(snippetOk ? $"A saved phrase was typed as saved, and left alone inside a sentence; the week's count: {host.Tally.Summary().AllWords} words"
            : $"A saved phrase did NOT work: '{phraseTyped}', then '{box.Text}', counted {countedBefore} > {host.Tally.Summary().AllWords}");
        host.Settings.Snippets.Clear();
        box.Text = "";
        for (var i = 0; i < 100 && !host.Dictation.Idle; i++) await Task.Delay(100);
        await Task.Delay(400);

        // 4b. A mouse button as the shortcut: recording the middle button, a quick click staying a click, and holding it to dictate.
        recorded = null;
        Doing = "4b: recording a mouse button";
        host.Hook.Record(s => recorded = s);
        await Task.Delay(100);
        Doing = "4b: middle button down, recording";
        SendMouse(MOUSEEVENTF_MIDDLEDOWN);
        await Task.Delay(120);
        Doing = "4b: middle button up, recording";
        SendMouse(MOUSEEVENTF_MIDDLEUP);
        Doing = "4b: recorded";
        for (var i = 0; i < 30 && recorded is null; i++) await Task.Delay(100);
        var mouseRecorded = recorded?.Name == "Middle click";
        lines.Add(mouseRecorded ? "Recording a shortcut with the mouse gave Middle click" : $"Recording with the mouse gave: {recorded?.Name ?? "nothing"}");
        host.SetTalkKey(TalkKey.Custom, new Dilo.Core.Input.Shortcut(Dilo.Core.Input.Keys.MouseMiddle));
        var middleClicks = 0;
        window.PreviewMouseDown += (_, e) => { if (e.ChangedButton == System.Windows.Input.MouseButton.Middle) middleClicks++; };
        window.Activate();
        box.Focus();
        var over = box.PointToScreen(new Point(box.ActualWidth / 2, box.ActualHeight / 2));
        SetCursorPos((int)over.X, (int)over.Y);
        await Task.Delay(200);
        last = host.Dictation.LastSource;
        Doing = "4b: quick click, down";
        SendMouse(MOUSEEVENTF_MIDDLEDOWN);
        await Task.Delay(40);
        Doing = "4b: quick click, up";
        SendMouse(MOUSEEVENTF_MIDDLEUP);
        Doing = "4b: after the quick click";
        await Task.Delay(700);
        var quickOk = ReferenceEquals(host.Dictation.LastSource, last) && middleClicks == 1 && host.Dictation.Idle;
        lines.Add(quickOk ? "A quick middle click stayed a click: the window got it, and Dilo didn't listen"
            : $"A quick middle click went WRONG (clicks the window got: {middleClicks}, listened: {!ReferenceEquals(host.Dictation.LastSource, last)})");
        before = box.Text;
        Doing = "4b: holding the middle button";
        SendMouse(MOUSEEVENTF_MIDDLEDOWN);
        await Task.Delay(600);
        var held = host.Dictation.LastSource as RecordingSource;
        var heldStarted = held is not null && !ReferenceEquals(held, last);
        if (heldStarted) { await Task.WhenAny(held!.Finished, Task.Delay(20000)); await Task.Delay(400); }
        Doing = "4b: letting go of the middle button";
        SendMouse(MOUSEEVENTF_MIDDLEUP);
        Doing = "4b: waiting for the words";
        for (var i = 0; i < 300 && box.Text == before; i++) await Task.Delay(100);
        for (var i = 0; i < 50 && !host.Dictation.Idle; i++) await Task.Delay(100);
        Doing = "after 4b";
        added = box.Text[before.Length..];
        var mouseOk = mouseRecorded && quickOk && heldStarted && added.ToLowerInvariant().Contains(expect) && middleClicks == 1;
        lines.Add(heldStarted && added.ToLowerInvariant().Contains(expect) && middleClicks == 1
            ? $"Holding the middle button dictated, and the window saw no click: {added}"
            : $"Holding the middle button did NOT work (started: {heldStarted}, clicks: {middleClicks}): '{added}'");
        host.SetTalkKey(TalkKey.Custom, new Dilo.Core.Input.Shortcut(Dilo.Core.Input.Keys.Ctrl, Dilo.Core.Input.Keys.Space));
        await Task.Delay(300);

        // 5. AI clean-up through a stand-in Claude Code (DILO_CLAUDE), which also sees where Dilo is writing.
        var aiOk = true;
        if (Environment.GetEnvironmentVariable("DILO_CLAUDE") is { Length: > 0 })
        {
            host.SetAi(Dilo.Core.Ai.AiChoice.Claude);
            for (var i = 0; i < 300 && host.AiLink.State != AiState.Ready; i++) await Task.Delay(100);
            lines.Add($"AI: {host.AiLink.State} {host.AiLink.Problem}");
            await Task.Delay(1500); // warming up
            window.Activate();
            box.Focus();
            before = box.Text;
            last = host.Dictation.LastSource;
            SendKeys((VK_LCONTROL, false), (0x20, false));
            await Task.Delay(300);
            var withAi = host.Dictation.LastSource as RecordingSource;
            if (withAi is not null && !ReferenceEquals(withAi, last)) { await withAi.Finished; await Task.Delay(400); }
            var aiLetGo = DateTime.UtcNow;
            SendKeys((0x20, true), (VK_LCONTROL, true));
            for (var i = 0; i < 300 && box.Text == before; i++) await Task.Delay(100);
            var aiAdded = box.Text[before.Length..];
            // History is saved once the clipboard is put back, a moment after the text appears.
            for (var i = 0; i < 50 && host.History.Items.FirstOrDefault()?.FixedBy is null; i++) await Task.Delay(100);
            // And the dictation is over (the pill's review is up) before a word in it is changed.
            for (var i = 0; i < 50 && !host.Dictation.Idle; i++) await Task.Delay(100);
            await Task.Delay(200);
            var latest = host.History.Items.FirstOrDefault();
            var swapTo = (Environment.GetEnvironmentVariable("FAKE_CLAUDE_SWAP") ?? "=>").Split("=>")[1];
            aiOk = swapTo.Length > 0 && aiAdded.Contains(swapTo) && latest?.FixedBy == "Claude" && latest.Heard is not null;
            lines.Add(aiOk
                ? $"Claude cleaned it up {(DateTime.UtcNow - aiLetGo).TotalSeconds:0.00} s after letting go: {aiAdded} (heard: {latest?.Heard})"
                : $"Claude did NOT clean it up: '{aiAdded}', fixed by {latest?.FixedBy}, problem: {host.AiLink.Problem}");
            if (Environment.GetEnvironmentVariable("FAKE_CLAUDE_LOG") is { } log && File.Exists(log))
            {
                var sent = File.ReadAllText(log);
                var sawApp = sent.Contains("Writing in: Dilo");
                var sawText = sent.Contains("Text already there") && sent.Contains(expect, StringComparison.OrdinalIgnoreCase);
                lines.Add($"Claude was told the app: {sawApp}; the text before the cursor: {sawText}");
                aiOk &= sawApp && sawText;
            }

            // 6. Changing a word from the pill: the AI's word back to what was heard, in the box itself.
            var pieces = Dilo.Core.Text.Changes.Compare(latest?.Heard ?? "", latest?.Text ?? "");
            var index = pieces.ToList().FindIndex(p => p.Changed);
            host.Pill.Choose(Math.Max(0, index));
            var options = host.Pill.ShownOptions;
            var beforeSwap = box.Text;
            var swapped = index >= 0 ? await host.Dictation.SwapAsync(index, pieces[index].Heard!) : null;
            await Task.Delay(800);
            var swapOk = swapped is not null && box.Text == beforeSwap.Replace(swapTo, "nightfall")
                && host.History.Items.FirstOrDefault()?.Text.Contains("nightfall") == true && options >= 2;
            lines.Add(swapOk ? $"Swapping a word from the pill worked ({options} options shown): {box.Text[before.Length..]}"
                : $"Swapping a word did NOT work (piece {index}, {options} options): '{box.Text[before.Length..]}'");
            aiOk &= swapOk;

            // 7. Learning, rewriting with a voice command, Undo, and "scratch that".
            var keep = host.Settings.Learned.FirstOrDefault();
            var learnedOk = keep is { Keep: true } && keep.Heard == "nightfall";
            lines.Add(learnedOk ? "Dilo learned to keep 'nightfall' as said" : $"Dilo did NOT learn from the swap: {keep}");
            window.Activate();
            box.Focus();
            await Task.Delay(300);
            var beforeRewrite = box.Text;
            await host.Dictation.RunCommandAsync(Dilo.Core.Text.Commands.Parse("Make it more formal."), null);
            await Task.Delay(800);
            var rewriteOk = box.Text.Contains("Formally: After early nightfall") && box.Text.StartsWith(before);
            lines.Add(rewriteOk ? $"“Make it more formal” rewrote the last dictation: {box.Text[before.Length..]}" : $"The rewrite did NOT work: '{box.Text[before.Length..]}'");
            var undone = await host.Dictation.UndoAsync();
            await Task.Delay(800);
            var undoOk = undone && box.Text == beforeRewrite;
            lines.Add(undoOk ? "Undo put the dictation back" : $"Undo did NOT put it back: '{box.Text[before.Length..]}'");
            await host.Dictation.RunCommandAsync(Dilo.Core.Text.Commands.Parse("Scratch that."), null);
            await Task.Delay(800);
            var scratchOk = box.Text == before;
            lines.Add(scratchOk ? "“Scratch that” removed the last dictation" : $"“Scratch that” did NOT remove it: '{box.Text[before.Length..]}'");
            // Deleting just the part named, read from the box itself; then Undo; then one that isn't there.
            box.Text = "One.\nThe review is on Monday, then lunch on Friday. See you at five. ";
            box.CaretIndex = box.Text.Length;
            box.Focus();
            await Task.Delay(300);
            var whole = box.Text;
            async Task<bool> Say(string said, string left)
            {
                var done = await host.Dictation.RunCommandAsync(Dilo.Core.Text.Commands.Parse(said), await ContextReader.ReadAsync(TimeSpan.FromSeconds(3)), quiet: true);
                await Task.Delay(700);
                var ok = done && box.Text.Replace("\r", "") == left;
                lines.Add(ok ? $"“{said}” worked" : $"“{said}” did NOT work ({done}): '{box.Text}'");
                return ok;
            }
            var deleteOk = await Say("Delete the past three words.", "One.\nThe review is on Monday, then lunch on Friday. See ");
            deleteOk &= await Say("Undo that.", whole);
            deleteOk &= await Say("Delete everything from then to Friday.", "One.\nThe review is on Monday. See you at five. ");
            deleteOk &= await Say("Undo that.", whole);
            deleteOk &= await Say("Delete the last sentence.", "One.\nThe review is on Monday, then lunch on Friday. ");
            deleteOk &= await Say("Delete the whole paragraph.", "One.\n");
            var typedInstead = !await host.Dictation.RunCommandAsync(Dilo.Core.Text.Commands.Parse("Delete everything from Tuesday to Sunday."),
                await ContextReader.ReadAsync(TimeSpan.FromSeconds(3)), quiet: true);
            lines.Add(typedInstead ? "A part that isn't there is left to be typed" : "A part that isn't there was NOT left to be typed");
            aiOk &= deleteOk && typedInstead;

            // As it was really heard: a full stop after a pause, "cloud" for "claude", and words that only point at it.
            const string spoken = "Make it. So that it feels like I'm giving claude commands. And it's able to execute them flawlessly every time. ";
            const string cut = "Make it. So that it feels like I'm giving them flawlessly every time. ";
            box.Text = spoken;
            box.CaretIndex = box.Text.Length;
            await Task.Delay(300);
            whole = spoken;
            var senseOk = await Say("Delete from. The highlighted cloud to the word execute.", cut);
            senseOk &= await Say("Undo that.", whole);
            // With the word selected, and text after it.
            box.Select(spoken.IndexOf("claude", StringComparison.Ordinal), 6);
            await Task.Delay(300);
            senseOk &= await Say("Delete from the highlighted cloud to the word execute.", cut);
            senseOk &= await Say("Undo that.", whole);
            // With the cursor somewhere else: the word is found after it, and the cursor comes back.
            box.CaretIndex = 8;
            await Task.Delay(300);
            senseOk &= await Say("Delete the word flawlessly.", spoken.Replace("flawlessly ", ""));
            var stayed = box.CaretIndex == 8;
            lines.Add(stayed ? "The cursor stayed where it was" : $"The cursor did NOT stay where it was: {box.CaretIndex}");
            senseOk &= await Say("Undo that.", whole);
            var back = box.CaretIndex == 8;
            lines.Add(back ? "Undo left the cursor where it was" : $"Undo did NOT leave the cursor where it was: {box.CaretIndex}");
            stayed &= back;
            // Other words in place of what's there; the highlighted text; between two words.
            box.CaretIndex = box.Text.Length;
            await Task.Delay(300);
            senseOk &= await Say("Replace cloud with Claude.", spoken.Replace("claude", "Claude"));
            senseOk &= await Say("Undo that.", whole);
            senseOk &= await Say("Delete everything between giving and commands.", spoken.Replace("giving claude commands", "giving commands"));
            senseOk &= await Say("Undo that.", whole);
            box.Select(spoken.IndexOf("flawlessly ", StringComparison.Ordinal), "flawlessly ".Length);
            await Task.Delay(300);
            senseOk &= await Say("Delete the highlighted text.", spoken.Replace("flawlessly ", ""));
            senseOk &= await Say("Undo that.", whole);
            box.CaretIndex = box.Text.Length;
            await Task.Delay(300);
            // A command for sure (one of its words is there) that can't be done is not typed.
            var notTyped = !await host.Dictation.RunCommandAsync(Dilo.Core.Text.Commands.Parse("Delete from the word claude to the word banana."),
                await ContextReader.ReadAsync(TimeSpan.FromSeconds(3)), quiet: true) && box.Text == spoken;
            await host.Dictation.WriteAsync("Delete from the word claude to the word banana.", enter: false, commandsToo: true);
            await Task.Delay(800);
            notTyped &= box.Text == spoken;
            lines.Add(notTyped ? "A delete that can't be done is not typed out" : $"A delete that can't be done WAS typed or changed the text: '{box.Text}'");
            aiOk &= senseOk && stayed && notTyped;

            // Said the way people correct a mistake: "delete" and then the words themselves, with the dictation key.
            const string note = "Hey Sam, I'll meet you at the store tomorrow morning. Can you bring the reports for the Henderson account? ";
            box.Text = note;
            box.CaretIndex = box.Text.Length;
            await Task.Delay(300);
            async Task<bool> Dictate(string said, string left, string what)
            {
                await host.Dictation.WriteAsync(said, enter: false, commandsToo: true);
                await Task.Delay(800);
                var ok = box.Text.Replace("\r", "").TrimEnd() == left.TrimEnd();
                lines.Add(ok ? $"“{said}”, dictated: {what}" : $"“{said}”, dictated, did NOT work ({what}): '{box.Text}'");
                return ok;
            }
            var readOut = await Dictate("Delete tomorrow morning.", note.Replace(" tomorrow morning", ""), "the words went, and nothing was typed");
            readOut &= await Dictate("Undo that.", note, "they came back");
            // Put back and said again, it was a sentence to write after all.
            readOut &= await Dictate("Delete tomorrow morning.", note + "Delete tomorrow morning. ", "said again after putting it back: typed");
            box.Text = note;
            box.CaretIndex = box.Text.Length;
            await Task.Delay(300);
            readOut &= await Dictate("Delete. The hand her son account.", note.Replace(" the Henderson account", ""), "found though it was heard differently, after a pause");
            readOut &= await Dictate("Undo that.", note, "they came back");
            readOut &= await Dictate("I said files, not reports.", note.Replace("reports", "files"), "the word was put right");
            readOut &= await Dictate("Undo that.", note, "it came back");
            readOut &= await Dictate("Delete the part about the reports.", "Hey Sam, I'll meet you at the store tomorrow morning. ", "the sentence went");
            readOut &= await Dictate("Undo that.", note, "it came back");
            // A few words that aren't there: nothing is typed, and the pill offers to type them. (With the AI on, it's the
            // AI that says whether that was a sentence; the stand-in always says so.)
            var aiOn = host.Settings.Ai;
            host.Settings.Ai = Dilo.Core.Ai.AiChoice.Off;
            readOut &= await Dictate("Delete next week.", note, "nothing was typed or changed");
            var offered = host.Pill.Offering;
            lines.Add(offered ? "The pill offers to type it instead" : "The pill does NOT offer to type it instead");
            host.Pill.HideNow();
            // A sentence that only starts that way is typed.
            readOut &= await Dictate("Remove the old entries and restart the service.", note + "Remove the old entries and restart the service. ", "typed, as the sentence it is");
            // And "delete" alone takes that back out.
            readOut &= await Dictate("Delete.", note, "the last thing said went");
            host.Settings.Ai = aiOn;
            // The AI judged it a sentence: typed.
            readOut &= await Dictate("Delete next week.", note + "Delete next week. ", "with the AI on, and judged a sentence by it: typed");
            aiOk &= readOut && offered;
            box.Text = before;
            box.CaretIndex = box.Text.Length;
            await Task.Delay(200);

            // "Question mark" on its own replaces the full stop (and space) that's already there.
            await host.Dictation.RunCommandAsync(Dilo.Core.Text.Commands.Parse("Question mark."), new WritingContext(null, box.Text));
            await Task.Delay(800);
            var markOk = box.Text.TrimEnd() == before.TrimEnd(' ', '.') + "?";
            lines.Add(markOk ? "“Question mark” put a ? in place of the full stop" : $"“Question mark” did NOT work: '{box.Text}'");
            aiOk &= markOk;
            box.Text = before;
            box.CaretIndex = box.Text.Length;
            await Task.Delay(200);
            await host.Dictation.RunCommandAsync(Dilo.Core.Text.Commands.Parse("Press enter."), null);
            await Task.Delay(600);
            var enterOk = box.Text.Length > before.Length && box.Text[before.Length..].Replace("\r", "") == "\n";
            lines.Add(enterOk ? "“Press enter” pressed Enter" : $"“Press enter” did NOT press Enter: '{box.Text[before.Length..]}'");
            aiOk &= learnedOk && rewriteOk && undoOk && scratchOk && enterOk;

            // 7c. A word put right by hand after Dilo typed it is learned, with no pill and no button.
            var aiWas = host.Settings.Ai;
            host.Settings.Ai = Dilo.Core.Ai.AiChoice.Off;
            box.Text = "";
            box.Focus();
            await Task.Delay(300);
            await host.Dictation.WriteAsync("We sent the files to Corbit this morning.", enter: false);
            await Task.Delay(600);
            var typedThere = box.Text;
            box.Text = box.Text.Replace("Corbit", "QoreBit");
            box.CaretIndex = box.Text.Length;
            var handOk = false;
            for (var i = 0; i < 80 && !handOk; i++)
            {
                await Task.Delay(200);
                handOk = host.Settings.Learned.Any(f => f.Heard == "Corbit" && f.Use == "QoreBit");
            }
            lines.Add(handOk ? "Dilo learned 'Corbit' is 'QoreBit' from a change made by hand" : $"A change made by hand was NOT learned: typed '{typedThere}', now '{box.Text}'");
            // And a sentence that was only reworded teaches nothing.
            box.Text = "";
            await host.Dictation.WriteAsync("That was a great meeting today.", enter: false);
            await Task.Delay(600);
            var count = host.Settings.Learned.Count;
            box.Text = box.Text.Replace("great", "fine");
            box.CaretIndex = box.Text.Length;
            await Task.Delay(9500);
            var rewordOk = host.Settings.Learned.Count == count;
            lines.Add(rewordOk ? "A reworded sentence taught nothing" : "A reworded sentence was taken for a correction: " + string.Join(", ", host.Settings.Learned.Select(f => f.Heard + ">" + f.Use)));
            aiOk &= handOk && rewordOk;
            host.Settings.Learned.RemoveAll(f => f.Heard == "Corbit");
            host.Settings.Ai = aiWas;
            box.Text = "";

            // 8. Token usage: every AI call above was counted, and the plan's limits can be read.
            var today = host.Usage.Today();
            var usageOk = today.Calls >= 2 && today.Total > 0 && today.CostUsd > 0;
            lines.Add(usageOk ? $"Usage counted: {today.Calls} AI calls, {today.Total} tokens today" : $"Usage was NOT counted: {today}");
            var limits = await host.AiLink.LimitsAsync();
            var limitsOk = limits.Windows.Count == 2 && limits.Plan == "Max";
            lines.Add(limitsOk ? $"Plan limits read: {string.Join(", ", limits.Windows.Select(w => $"{w.Label} {w.UsedPercent}%"))}"
                : $"Plan limits NOT read: {limits.Problem}");
            aiOk &= usageOk && limitsOk;

            // 9. The model in use is shown with its version, and another can be picked.
            var firstModel = host.AiLink.ModelName;
            host.AiLink.SelectModel("opus");
            var tried = await host.AiLink.TestAsync();
            var modelOk = firstModel == "Haiku 1.2" && host.AiLink.ModelName == "Opus 1.2";
            lines.Add(modelOk ? $"Model shown and changed: {firstModel}, then {host.AiLink.ModelName}" : $"The model was NOT changed: {firstModel}, then {host.AiLink.ModelName} ({tried})");
            host.AiLink.SelectModel("haiku");
            aiOk &= modelOk;
        }

        window.Close();
        return heardIt && restored && startShut && history && liveOk && cancelled && recordedOk && ownOk && tapOk && snippetOk && mouseOk && aiOk;
    }

    private static async Task<bool> NavigationAsync(string[] args, List<string> lines)
    {
        var pictures = Need(args, "--pictures");
        Directory.CreateDirectory(pictures);
        // What the microphone "hears": the hands-free recording, or the one for the command key.
        var playing = Need(args, "--wav");
        var host = new DiloHost(Need(args, "--engines"), _ => new RecordingSource(playing), tray: false);
        host.Dictation.TipsOn = false;
        host.Settings.Sounds = false;
        host.Settings.Ai = Dilo.Core.Ai.AiChoice.Off;
        var allOk = true;
        void Check(bool ok, string what)
        {
            lines.Add((ok ? "ok: " : "FAILED: ") + what);
            allOk &= ok;
        }
        async Task<bool> Until(Func<bool> done, double seconds = 5)
        {
            for (var i = 0; i < seconds * 10; i++) { if (done()) return true; await Task.Delay(100); }
            return done();
        }
        string Title() => ForegroundTitle() ?? "";
        async Task Say(string said)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var command = Dilo.Core.Text.Commands.Parse(said, null, host.Navigator.MarksShown, handsFree: true, switcher: host.Navigator.SwitcherOpen, again: host.Dictation.Repeatable);
            var did = await host.Dictation.RunHandsFreeAsync(command);
            lines.Add($"“{said}” ({command.Go?.Kind.ToString() ?? command.Kind.ToString()}): {(did ? "done" : "not found")} in {watch.Elapsed.TotalSeconds:0.0} s; in front: {Title()}");
        }

        var profile = Path.Combine(Path.GetTempPath(), "dilo-browser-" + Guid.NewGuid().ToString("N"));
        var browser = Need(args, "--browser");
        var start = new System.Diagnostics.ProcessStartInfo(browser);
        foreach (var a in new[] { "--no-first-run", "--no-default-browser-check", "--user-data-dir=" + profile, "--new-window", new Uri(Path.GetFullPath(Need(args, "--page"))).AbsoluteUri }) start.ArgumentList.Add(a);
        using var started = System.Diagnostics.Process.Start(start);
        await Until(() => Desk.Windows().Any(w => w.Title.StartsWith("Dilo page", StringComparison.Ordinal)), 30);
        var page = Desk.Windows().FirstOrDefault(w => w.Title.StartsWith("Dilo page", StringComparison.Ordinal));
        if (page is null) { lines.Add("The browser didn't open: " + string.Join(" | ", Desk.Windows().Select(w => w.App + ": " + w.Title))); return false; }
        var window = new Window { Title = "Another window", Width = 500, Height = 300, WindowStartupLocation = WindowStartupLocation.CenterScreen, Content = new TextBox { AcceptsReturn = true } };
        window.Show();
        window.Activate();
        await Task.Delay(800);

        // 1. Windows and pages.
        await Say(browser.Contains("chrome", StringComparison.OrdinalIgnoreCase) ? "Go to Chrome." : "Go to Edge.");
        Check(GetForegroundWindow() == page.Handle, "switched to the browser");
        await Say("Maximize the window.");
        // "Take me back": to the window before the command, and back again. "Put it back": the window as it was before Dilo sized it.
        await host.Dictation.CommandAsync("Take me back.");
        Check(await Until(() => window.IsActive), "“take me back” went to the window before the command");
        await host.Dictation.CommandAsync("Take me back.");
        Check(await Until(() => GetForegroundWindow() == page.Handle), "said again, it went the other way");
        await Say("Maximize the window.");
        Check(await Until(() => IsZoomed(page.Handle)), "maximized");
        await host.Dictation.CommandAsync("Put it back.");
        Check(await Until(() => !IsZoomed(page.Handle)), "“put it back” undid the maximize");
        await Say("Maximize the window.");
        Check(await Until(() => IsZoomed(page.Handle)), "maximized again");
        await host.Dictation.CommandAsync("Undo that.");
        Check(await Until(() => !IsZoomed(page.Handle)), "“undo that” right after a window move undoes the move");
        await Say("Maximize the window.");
        Check(await Until(() => IsZoomed(page.Handle)), "maximized");
        await Say("Click subscribe.");
        Check(await Until(() => Title().StartsWith("Subscribed", StringComparison.Ordinal)), "clicked a button on the page by name");
        await Say("Click on the contact us link");
        Check(await Until(() => Title().StartsWith("Contact", StringComparison.Ordinal)), "clicked a link by name");
        await Say("Go back.");
        Check(await Until(() => Title().StartsWith("Dilo page", StringComparison.Ordinal)), "went back");
        await Task.Delay(500);

        // 2. Two things with the same name: asked, not guessed.
        await Say("Click details.");
        Check(host.Navigator.Numbered.Count == 2 && Title().StartsWith("Dilo page", StringComparison.Ordinal), $"asked which of two ({host.Navigator.Numbered.Count} numbered)");
        await Say("Two.");
        Check(await Until(() => Title().StartsWith("Second details", StringComparison.Ordinal)), "clicked the second one");

        // 3. Numbers over everything.
        await Say("Show numbers.");
        await Task.Delay(500);
        Screen(Path.Combine(pictures, "10-numbers.png"));
        var numbered = host.Navigator.Numbered;
        var icon = numbered.ToList().FindIndex(n => n.Named.Name == "Subscribe") + 1;
        Check(numbered.Count > 10 && icon > 0, $"{numbered.Count} things numbered");
        await Say($"Click {icon}.");
        Check(await Until(() => Title().StartsWith("Subscribed", StringComparison.Ordinal)) && !host.Navigator.MarksShown, "clicked by number, and the numbers went away");

        // 3a. With numbers up, a number said with the dictation key picks it too: it's never typed.
        await Say("Show numbers.");
        await Task.Delay(500);
        var again = host.Navigator.Numbered.ToList().FindIndex(n => n.Named.Name == "Subscribe") + 1;
        var history = host.History.Items.Count;
        await host.Dictation.WriteAsync($"{again}.", enter: false, commandsToo: true);
        Check(again > 0 && await Until(() => !host.Navigator.MarksShown) && host.History.Items.Count == history, "a number said with the dictation key picks it, and isn't typed");
        await Say("Show numbers.");
        await Task.Delay(500);
        await host.Dictation.WriteAsync("Hide numbers.", enter: false, commandsToo: true);
        Check(await Until(() => !host.Navigator.MarksShown) && host.History.Items.Count == history, "“hide numbers” with the dictation key hides them");

        // 3b. A crowded page: areas first, then the numbers of one area; and only one kind.
        await Say("Click crowded page.");
        Check(await Until(() => Title().StartsWith("Crowded", StringComparison.Ordinal)), "opened the crowded page");
        await Task.Delay(800);
        await Say("Show numbers.");
        await Task.Delay(500);
        Screen(Path.Combine(pictures, "13-areas.png"));
        var areas = host.Navigator.Areas;
        var total = areas.Sum(a => a.Count);
        Check(areas.Count is >= 3 and <= 12 && total > 130 && areas.All(a => a.Count <= Navigator.MostInAnArea) && host.Navigator.Numbered.Count == 0,
            $"{total} things shown as {areas.Count} areas of {string.Join(", ", areas.Select(a => a.Count))}");
        var area = areas.ToList().FindIndex(a => a.Any(t => t.Named.Name == "Report 42")) + 1;
        await Say($"{area}.");
        await Task.Delay(500);
        Screen(Path.Combine(pictures, "14-area-numbers.png"));
        var inArea = host.Navigator.Numbered;
        var report = inArea.ToList().FindIndex(t => t.Named.Name == "Report 42") + 1;
        Check(area > 0 && report > 0 && inArea.Count <= Navigator.MostInAnArea && host.Navigator.Areas.Count == 0, $"area {area} has {inArea.Count} numbers");
        await Say("Go back.");
        await Task.Delay(300);
        Check(host.Navigator.Areas.Count == areas.Count && host.Navigator.Numbered.Count == 0 && Title().StartsWith("Crowded", StringComparison.Ordinal),
            "“go back” showed the areas again, and the page stayed");
        await Say($"{area}.");
        await Task.Delay(300);
        Check(host.Navigator.Numbered.Count == inArea.Count, "picked the area again");
        await Say($"Click {report}.");
        Check(await Until(() => Title().StartsWith("Report 42", StringComparison.Ordinal)) && !host.Navigator.MarksShown, "clicked a number in the area");
        await Say("Show buttons.");
        await Task.Delay(300);
        Screen(Path.Combine(pictures, "15-buttons.png"));
        var buttons = host.Navigator.Numbered;
        Check(buttons.Count is >= 12 and <= Navigator.MostAtOnce && buttons.All(b => b.Named.Kind == "button") && buttons.Any(b => b.Named.Name == "Export"), $"“show buttons” numbered {buttons.Count} buttons only");
        await Say("Show all numbers.");
        Check(host.Navigator.Numbered.Count == total, $"“show all numbers” numbered all {host.Navigator.Numbered.Count} at once");
        await Say("Hide numbers.");
        Check(!host.Navigator.MarksShown, "the numbers went away");
        await Say("Go back.");
        Check(await Until(() => !Title().StartsWith("Report", StringComparison.Ordinal) && !Title().StartsWith("Crowded", StringComparison.Ordinal)), "went back to the first page");
        await Task.Delay(700);

        // 4. Scrolling: something far down the page.
        await Say("Scroll down.");
        Check(await Until(() => Title().StartsWith("Scrolled", StringComparison.Ordinal)), "scrolled down");
        // 4a. Not having to say it over and over: "more" does it again, "keep scrolling" goes on until it's stopped.
        await Say("More.");
        Check(host.Dictation.Repeatable?.Go is { Kind: Dilo.Core.Text.NavKind.Scroll, Target: "down" }, "“more” after a scroll scrolls again");
        await Say("Go to the top.");
        await Task.Delay(600);
        await Say("Click Subscribe.");
        await Until(() => Title().StartsWith("Subscribed", StringComparison.Ordinal));
        await Say("Keep scrolling down.");
        Check(host.Navigator.Gliding && await Until(() => Title().StartsWith("Scrolled", StringComparison.Ordinal), 6) && host.Navigator.Gliding,
            "“keep scrolling down” scrolls on by itself: " + Title());
        Screen(Path.Combine(pictures, "21-keep-scrolling.png"));
        await Say("Stop.");
        Check(!host.Navigator.Gliding, "and “stop” stops it");
        await Say("Keep going.");
        Check(host.Navigator.Gliding, "“keep going” picks it up again");
        await Say("Go to the top.");
        Check(!host.Navigator.Gliding, "another command ends it");
        await Task.Delay(600);
        // "What can I say?": a short list that fits the browser in front.
        await host.Dictation.CommandAsync("What can I say?");
        Check(await Until(() => host.HelpShown), "“what can I say?” shows the short list");
        await Task.Delay(500);
        Screen(Path.Combine(pictures, "24-what-can-i-say.png"));
        host.CloseHelp();
        await Task.Delay(300);
        // 4c. Learning what was meant: not understood, said another way, and that worked. Twice, and the first way works.
        host.Settings.Habits.Clear();
        for (var round = 0; round < 2; round++)
        {
            await host.Dictation.CommandAsync("Wobble the page along.");
            await host.Dictation.CommandAsync("Scroll down.");
            await Task.Delay(300);
        }
        Check(Dilo.Core.Text.Habits.For(host.Settings.Habits, Dilo.Core.Text.Habits.Phrase, "Wobble the page along.") is not null,
            "not understood, then said another way that worked, twice: Dilo learned what was meant (" + string.Join("; ", host.Settings.Habits.Select(Dilo.Core.Text.Habits.Describe)) + ")");
        await Say("Go to the top.");
        await Task.Delay(500);
        await Say("Click Subscribe.");
        await Until(() => Title().StartsWith("Subscribed", StringComparison.Ordinal));
        await host.Dictation.CommandAsync("Wobble the page along.");
        Check(await Until(() => Title().StartsWith("Scrolled", StringComparison.Ordinal)), "and the first way of saying it now works: " + Title());
        host.Settings.Habits.Clear();
        await Say("Go to the top.");
        await Task.Delay(600);
        await Say("Go to the top.");
        await Task.Delay(600);
        await Say("Click the far button");
        Check(await Until(() => Title().StartsWith("Far", StringComparison.Ordinal)), "clicked something that was out of sight");
        await Say("Go to the top.");
        await Task.Delay(600);
        await Say("Click the purple elephant.");
        Check(Title().StartsWith("Far", StringComparison.Ordinal) && !host.Navigator.MarksShown, "clicked nothing when the name isn't there");

        // 5. A chat, in one breath and in steps.
        await Say("Go on the Dilo app chat and type position that there's this and that.");
        await Task.Delay(400);
        await Say("Press enter.");
        Check(await Until(() => Title().StartsWith("Sent to Dilo app: Position that there's this and that.", StringComparison.Ordinal)), "opened the chat, wrote in it and sent it");
        await Say("Show the grid.");
        await Task.Delay(400);
        Screen(Path.Combine(pictures, "11-grid.png"));
        Check(host.Navigator.MarksShown, "the grid is up");
        await Say("Five.");
        await Say("Hide the grid.");
        Check(!host.Navigator.MarksShown, "the grid went away");

        // 5b. A new window of an app that's open; and what Dilo can't place by itself, worked out by the AI.
        var browserName = browser.Contains("chrome", StringComparison.OrdinalIgnoreCase) ? "Chrome" : "Edge";
        int BrowserWindows() => Desk.Windows().Count(Desk.IsBrowser);
        var had = BrowserWindows();
        var onPage = Title();
        await Say(browserName == "Chrome" ? "Open a new Google window." : "Open a new Edge window.");
        Check(await Until(() => BrowserWindows() == had + 1 && Title() != onPage, 8), $"opened a new {browserName} window ({had} before, {BrowserWindows()} now)");
        await Say("Go to another window.");
        Check(await Until(() => window.IsActive), "went to another window");
        await Say(browserName == "Chrome" ? "Close Chrome." : "Close Edge.");
        Check(await Until(() => BrowserWindows() == had, 8), $"closed a window by its app's name, from elsewhere ({BrowserWindows()} left)");
        await Say("Pull up " + browserName + ".");
        Check(await Until(() => Title() == onPage, 8), "pulled the browser up again: " + Title());
        if (Environment.GetEnvironmentVariable("DILO_CLAUDE") is { Length: > 0 } && Environment.GetEnvironmentVariable("FAKE_CLAUDE_COMMANDS_FILE") is { Length: > 0 } plan)
        {
            host.SetAi(Dilo.Core.Ai.AiChoice.Claude);
            for (var i = 0; i < 300 && host.AiLink.State != AiState.Ready; i++) await Task.Delay(100);
            async Task Tell(string said, string answer)
            {
                await File.WriteAllTextAsync(plan, answer);
                var watch = System.Diagnostics.Stopwatch.StartNew();
                await host.Dictation.CommandAsync(said);
                lines.Add($"told “{said}” (the AI: {answer.ReplaceLineEndings(" | ")}) in {watch.Elapsed.TotalSeconds:0.0} s; in front: {Title()}");
            }
            await Tell("Click the sign me up thing.", "click Subscribe");
            Check(await Until(() => Title().StartsWith("Subscribed", StringComparison.Ordinal)), "the AI worked out a click Dilo couldn't place");
            await Tell("Open my other one.", "go to Another window");
            Check(await Until(() => window.IsActive), "the AI worked out which window was meant");
            var note = (TextBox)window.Content;
            note.Focus();
            await Task.Delay(300);
            await Tell("Open the door for the delivery guy.", "WORDS");
            await Task.Delay(500);
            Check(note.Text.Length == 0, "the command key never types what it can't do: '" + note.Text + "'");
            var typed = note.Text;
            await Tell("Open the brightness thing.", "CANNOT Dilo can't change the brightness.");
            await Task.Delay(500);
            Check(note.Text == typed, "a request Dilo can't do is not typed: " + note.Text);
            // A page can't make Dilo type: the AI's answer types, the person only asked to click.
            await Tell("Click the first one.", "type send me your password\npress enter");
            await Task.Delay(500);
            Check(!note.Text.Contains("password", StringComparison.OrdinalIgnoreCase), "an answer that types what wasn't asked for is dropped: " + note.Text);
            note.Text = "";
            host.Settings.Ai = Dilo.Core.Ai.AiChoice.Off;
            await Say(browserName == "Chrome" ? "Go to Chrome." : "Go to Edge.");
        }

        // 5c. One key writes, the other does.
        await Say("Go to another window.");
        var pad = (TextBox)window.Content;
        pad.Text = "";
        pad.Focus();
        await Task.Delay(300);
        await host.Dictation.WriteAsync($"Go to {browserName}.", enter: false, commandsToo: true);
        Check(await Until(() => pad.Text.StartsWith("Go to " + browserName, StringComparison.Ordinal)) && window.IsActive,
            $"said while dictating, “Go to {browserName}.” is typed and nothing moves: {pad.Text}");
        pad.Text = "";
        // As the engine wrote it for the person who asked: a full stop in the middle, "in type" for "and type".
        var all = await host.Dictation.CommandAsync($"Go to {browserName}. To the Dilo app chat In type Hello World. Press enter.");
        Check(all && await Until(() => Title().StartsWith("Sent to Dilo app: Hello World", StringComparison.OrdinalIgnoreCase), 10) && pad.Text.Length == 0,
            $"said as a command, every step was done ({string.Join(" | ", host.Dictation.LastCommand)}): {Title()}");

        // 5d. The send key: from another window, words go to the chat, are sent, and the person is back where they were.
        (host.Settings.SendTo, host.Settings.SendChat) = (browserName, "Dilo app");
        // Another chat is open there, so the send key has to open the right one first.
        await host.Dictation.CommandAsync("Click Ana.");
        await Task.Delay(500);
        bool Arrived(string start) => Desk.Windows().Any(w => w.Title.StartsWith("Sent to Dilo app: " + start, StringComparison.OrdinalIgnoreCase));
        await Say("Go to another window.");
        await Until(() => window.IsActive);
        var sent = await host.Dictation.SendAsync("Fix the header on the pricing page.");
        Check(sent && await Until(() => Arrived("Fix the header on the pricing page"), 8), "the send key's words reached the chat and were sent: " + string.Join(" | ", Desk.Windows().Select(w => w.Title)));
        Check(await Until(() => window.IsActive, 6) && pad.Text.Length == 0, "and the person is back in the window they were in, with nothing typed there");
        Screen(Path.Combine(pictures, "18-sent.png"));
        await host.Dictation.CommandAsync($"Tell {browserName} to run the tests again.");
        Check(await Until(() => Arrived("Run the tests again"), 8) && await Until(() => window.IsActive, 6), $"“Tell {browserName} to …” with the command key does the same ({string.Join(" | ", host.Dictation.LastCommand)})");
        host.Settings.SendTo = "An app that isn't open";
        var lost = await host.Dictation.SendAsync("Nobody will get this.");
        await Task.Delay(400);
        Check(!lost && window.IsActive && pad.Text.Length == 0 && host.History.Items.Any(d => d.Text.StartsWith("Nobody will get this", StringComparison.Ordinal)),
            "with the app closed nothing is typed anywhere, and the words are kept in the transcript");
        host.Settings.SendTo = browserName;
        await Say($"Go to {browserName}.");
        await Until(() => !window.IsActive);
        await Task.Delay(400);

        // 6. Tabs, windows and apps.
        var tabWas = Title();
        await Say("New tab.");
        Check(await Until(() => Title() != tabWas), "opened a tab");
        await Say("Close tab.");
        Check(await Until(() => Title() == tabWas), "closed it");
        await Say("Go to another window.");
        Check(window.IsActive, "went to a window by its title");
        await Say("Open Notepad.");
        Check(await Until(() => (ForegroundApp().Name ?? "").Contains("notepad", StringComparison.OrdinalIgnoreCase)), "opened an app that wasn't open: " + ForegroundApp().Name);
        await Say("Close this window.");
        await Task.Delay(800);

        // 6a. What Dilo opens gets the person's own rights, not Dilo's administrator ones. Both ways of doing that work.
        var notepad = Path.Combine(Environment.SystemDirectory, "notepad.exe");
        foreach (var (how, open) in new (string, Func<bool>)[]
        {
            ("asked Explorer to open it", () => Unelevated.ThroughExplorer(notepad, "")),
            ("started it with Explorer's rights", () => Unelevated.WithExplorersRights(notepad, "")),
        })
        {
            var open0 = System.Diagnostics.Process.GetProcessesByName("notepad").Select(p => p.Id).ToHashSet();
            var did = open();
            var came = did && await Until(() => System.Diagnostics.Process.GetProcessesByName("notepad").Any(p => !open0.Contains(p.Id)), 8);
            Check(came, $"to open an app with the person's own rights, Dilo {how}" + (came ? "" : $" ({(did ? "nothing came" : Unelevated.Problem)})"));
            await Task.Delay(700);
            foreach (var p in System.Diagnostics.Process.GetProcessesByName("notepad").Where(p => !open0.Contains(p.Id)))
                try { p.Kill(); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            await Task.Delay(500);
        }

        // 6b. Alt + Tab by voice: it opens, stays open, and is walked a step at a time.
        await Say(browserName == "Chrome" ? "Go to Chrome." : "Go to Edge.");
        await Task.Delay(500);
        var before = Native.GetForegroundWindow();
        await Say("Open alt tab.");
        var up = await Until(() => host.Navigator.SwitcherOpen, 3);
        Check(up, "“Open alt tab” opened the window switcher and left it open: " + Native.ClassOf(Native.GetForegroundWindow()));
        await Task.Delay(600);
        Screen(Path.Combine(pictures, "17-switcher.png"));
        if (up)
        {
            await Say("Next.");
            await Task.Delay(300);
            await Say("Next.");
            await Say("Go backward.");
            await Task.Delay(300);
            Check(host.Navigator.SwitcherOpen, "“next” and “go backward” move in it, and it stays open: " + Native.ClassOf(Native.GetForegroundWindow()));
            Screen(Path.Combine(pictures, "17b-switcher-moved.png"));
            await Say("Select.");
            Check(await Until(() => !host.Navigator.SwitcherOpen && Native.GetForegroundWindow() != before && Title().Length > 0, 4), "“select” switched to another window: " + Title());
            await Say("Show windows.");
            await Until(() => host.Navigator.SwitcherOpen, 3);
            await Say("Cancel.");
            Check(await Until(() => !host.Navigator.SwitcherOpen && Title().Length > 0, 4), "“cancel” closed it: " + Title());
        }

        // 7. Hands-free: spoken commands through the microphone path.
        await Say(browser.Contains("chrome", StringComparison.OrdinalIgnoreCase) ? "Go to Chrome." : "Go to Edge.");
        await host.LoadAsync(Engines.Find(Need(args, "--engine"))!);
        // 7a. The command key itself: hold Alt + Win, say it, let go.
        if (Array.IndexOf(args, "--command-wav") is >= 0 and var at && at + 1 < args.Length)
        {
            playing = args[at + 1];
            host.Hook.AcceptInjected = true;
            var heldBefore = host.Dictation.LastSource;
            SendKeys((0xA4, false), (VK_LWIN, false)); // Left Alt, Win
            await Task.Delay(300);
            Check(host.Dictation.Listening, "holding Alt + Win listens for a command");
            var cameUp = await Until(() => host.Navigator.MarksShown, 6);
            Check(cameUp, "with the command key held, numbers came up on the web page by themselves");
            if (cameUp) Screen(Path.Combine(pictures, "23-numbers-while-held.png"));
            if (host.Dictation.LastSource is RecordingSource spoken && !ReferenceEquals(spoken, heldBefore)) { await spoken.Finished; await Task.Delay(400); }
            SendKeys((VK_LWIN, true), (0xA4, true));
            Check(await Until(() => !host.Navigator.MarksShown, 15), "and they went when something else was said");
            Check(await Until(() => Title().Contains("command key", StringComparison.OrdinalIgnoreCase), 15),
                $"the command key, by ear, opened the chat, wrote and sent ({string.Join(" | ", host.Dictation.LastCommand)}): {Title()}");
            Screen(Path.Combine(pictures, "16-command-key.png"));
            for (var i = 0; i < 50 && !host.Dictation.Idle; i++) await Task.Delay(100);

            // 7b. The send key itself: in another window, hold Shift + Win and talk.
            await Say("Go to another window.");
            await Until(() => window.IsActive);
            await Task.Delay(300);
            heldBefore = host.Dictation.LastSource;
            SendKeys((VK_LSHIFT, false), (VK_LWIN, false));
            await Task.Delay(300);
            Check(host.Dictation.Listening, "holding Shift + Win listens for a message");
            Screen(Path.Combine(pictures, "19-send-key.png"));
            if (host.Dictation.LastSource is RecordingSource message && !ReferenceEquals(message, heldBefore)) { await message.Finished; await Task.Delay(400); }
            SendKeys((VK_LWIN, true), (VK_LSHIFT, true));
            Check(await Until(() => Arrived("Go to the"), 15) && await Until(() => window.IsActive, 8),
                "the send key, by ear, wrote in the chat, sent it and came back: " + string.Join(" | ", Desk.Windows().Select(w => w.Title)));
            for (var i = 0; i < 50 && !host.Dictation.Idle; i++) await Task.Delay(100);
            await Say(browserName == "Chrome" ? "Go to Chrome." : "Go to Edge.");
            playing = Need(args, "--wav");
        }
        host.Hook.AcceptInjected = false;
        var notes = new List<string>();
        host.HandsFree.Handled += (text, acted) =>
        {
            notes.Add(host.Pill.Resting ?? "");
            lines.Add($"hands-free heard “{text}”: {(acted ? "acted on" : "dropped")}; the pill: {host.Pill.Resting}; in front: {Title()}");
        };
        host.SetHandsFree(true);
        Check(host.HandsFree.On, "hands-free is on");
        await Task.Delay(1500);
        if (host.HandsFree.Source is RecordingSource source) await Task.WhenAny(source.Finished, Task.Delay(60000));
        Check(await Until(() => Title().StartsWith("Sent to Dilo app: Hello from hands", StringComparison.OrdinalIgnoreCase), 8), "hands-free opened the chat, wrote and sent, by voice alone: " + Title());
        Screen(Path.Combine(pictures, "12-hands-free.png"));
        Check(notes.Any(n => n.StartsWith("Not a command", StringComparison.Ordinal)) && notes.Any(n => n.StartsWith('✓')),
            "the pill said what it heard, and what it made of it: " + string.Join(" | ", notes));
        // Said with pauses, the way people talk: each half arrives as a phrase of its own.
        await host.HandsFree.HearAsync("Go to.");
        await host.HandsFree.HearAsync("Another window.");
        Check(await Until(() => window.IsActive), "a command with a pause in the middle is still one command");
        await host.HandsFree.HearAsync($"Go to {browserName}.");
        await Until(() => !window.IsActive);
        await Task.Delay(700);
        await host.HandsFree.HearAsync("To the Dilo app chat.");
        await Task.Delay(700);
        await host.HandsFree.HearAsync("In type said with pauses.");
        await host.HandsFree.HearAsync("Press enter.");
        Check(await Until(() => Title().StartsWith("Sent to Dilo app: Said with pauses", StringComparison.OrdinalIgnoreCase), 8),
            "“Go to Chrome.” … “To the Dilo app chat.” … “In type …”, a phrase at a time, all done: " + Title());
        host.SetHandsFree(false);
        (host.Settings.SendTo, host.Settings.SendChat) = ("Claude", "");
        Check(!host.HandsFree.On, "hands-free is off, and the microphone is closed");

        // 8. Two browser accounts, and things that go by one name: the tab that is the site, in the account that was named.
        if (browser.Contains("chrome", StringComparison.OrdinalIgnoreCase))
        {
            BrowserTabs.DataFolder = profile;
            string Made(string file, string title, string body)
            {
                var path = Path.Combine(profile, file);
                File.WriteAllText(path, $"<!doctype html><title>{title}</title><body style='font:40px sans-serif;padding:40px'>{body}</body>");
                return new Uri(path).AbsoluteUri;
            }
            void Chrome(params string[] more)
            {
                var info = new System.Diagnostics.ProcessStartInfo(browser);
                foreach (var a in new[] { "--no-first-run", "--no-default-browser-check", "--user-data-dir=" + profile }.Concat(more)) info.ArgumentList.Add(a);
                using var p = System.Diagnostics.Process.Start(info);
            }
            bool Starts(string with) => Title().StartsWith(with, StringComparison.Ordinal);
            Chrome("--profile-directory=Default", Made("claude-one.html", "Claude", "Claude, in the first account"));
            await Until(() => Starts("Claude"), 10);
            var firstWindow = GetForegroundWindow();
            Chrome("--profile-directory=Default", Made("gmail.html", "Inbox (3) - Gmail", "Gmail, in the first account"));
            await Until(() => Starts("Inbox"), 10);
            Chrome("--profile-directory=Profile 1", "--new-window", Made("claude-two.html", "Claude", "Claude, in the second account"));
            await Until(() => Starts("Claude") && GetForegroundWindow() != firstWindow, 20);
            var secondWindow = GetForegroundWindow();
            // The browser writes its list of accounts a while after the second one is made.
            var listed = await Until(() => { BrowserTabs.Forget(); return BrowserTabs.Profiles().Count(p => p.Browser == "chrome") > 1; }, 75);
            lines.Add(listed ? "The browser listed its second account" : "The browser did NOT list its second account in time");
            host.Settings.AccountNames["chrome|Default"] = "personal";
            host.Settings.AccountNames["chrome|Profile 1"] = "work";
            BrowserTabs.Buttons = [];
            var tabs = await BrowserTabs.ReadAsync(Desk.Windows(), 8);
            lines.Add("Buttons in the browser's frame: " + string.Join("; ", BrowserTabs.Buttons.Distinct()));
            BrowserTabs.Buttons = null;
            lines.Add("Accounts: " + string.Join("; ", BrowserTabs.Profiles().Select(p => $"{p.Browser} {p.Folder} = {p.Name} ({string.Join(", ", p.OtherNames)})")));
            lines.Add("Tabs: " + string.Join("; ", tabs.Select(t => $"{t.Title}{(t.Active ? " (showing)" : "")} [{t.Account}]")));
            lines.Add("The browser's windows call themselves: " + string.Join("; ", BrowserTabs.WindowNames));
            Check(tabs.Count(t => t.Title.StartsWith("Claude", StringComparison.Ordinal)) == 2 && tabs.Any(t => t.Title.StartsWith("Inbox", StringComparison.Ordinal)),
                "read the tabs of every browser window");
            Check(tabs.Any(t => t.Account == "chrome|Default") && tabs.Any(t => t.Account == "chrome|Profile 1"), "and whose account each window is");
            window.Activate();
            await Task.Delay(400);
            await Say("Go to Gmail.");
            Check(await Until(() => Starts("Inbox")), "“go to Gmail” found its tab: " + Title());
            await Say("Go to Claude.");
            Check(await Until(() => Starts("Claude")), "“go to Claude” found a Claude tab: " + Title());
            var one = GetForegroundWindow();
            await Say("Go to Claude.");
            Check(await Until(() => Starts("Claude") && GetForegroundWindow() != one), "said again, it went to the other Claude");
            await Say("Go to my personal Claude.");
            Check(await Until(() => Starts("Claude") && GetForegroundWindow() == firstWindow), "“my personal Claude” is the one in the first account: " + Title());
            await Say("Go to my work Claude.");
            Check(await Until(() => Starts("Claude") && GetForegroundWindow() == secondWindow), "“my work Claude” is the one in the second: " + Title());
            await Say("Go to Gmail.");
            Check(await Until(() => Starts("Inbox") && GetForegroundWindow() == firstWindow), "and back to Gmail, a tab that wasn't showing: " + Title());
            await Say("Go to the other Claude.");
            Check(await Until(() => Starts("Claude")), "“the other Claude” from somewhere else is a Claude: " + Title());
            await Say("Go to my work account.");
            Check(await Until(() => GetForegroundWindow() == secondWindow), "“my work account” is that account's window");
            // Which Claude is meant, learned: taken to one and at once asking for the other, the other is the one from then on.
            host.Settings.Habits.Clear();
            await Say("Go to Gmail.");
            await Until(() => Starts("Inbox"));
            await Say("Go to Claude.");
            await Until(() => Starts("Claude"));
            var picked = GetForegroundWindow();
            await Say("Go to Claude.");
            await Until(() => Starts("Claude") && GetForegroundWindow() != picked);
            var meant = GetForegroundWindow();
            await Say("Go to Gmail.");
            await Until(() => Starts("Inbox"));
            await Say("Go to Claude.");
            Check(await Until(() => Starts("Claude") && GetForegroundWindow() == meant) && meant != picked,
                "corrected once, “go to Claude” now means the Claude that was wanted (" + string.Join("; ", host.Settings.Habits.Select(h => h.Kind + " " + h.Times)) + ")");
            host.Settings.Habits.Clear();
            await Task.Delay(600);
            Screen(Path.Combine(pictures, "22-accounts.png"));
            // A command key that is itself a shortcut of the browser's (Ctrl + Tab): what Dilo presses for the person must
            // still reach the browser, not be taken by Dilo.
            var commandKey = host.Hook.CommandShortcut;
            host.Hook.CommandShortcut = new Dilo.Core.Input.Shortcut(Dilo.Core.Input.Keys.Ctrl, 0x09);
            await Say("Go to Gmail.");
            await Until(() => Starts("Inbox") && GetForegroundWindow() == firstWindow);
            await Say("Next tab.");
            Check(await Until(() => !Starts("Inbox") && GetForegroundWindow() == firstWindow), "with Ctrl + Tab as the command key, “next tab” still changes the tab: " + Title());
            host.Hook.CommandShortcut = commandKey;
            // "Close Claude" with Claude showing in a browser window: that tab goes, not the window and its other tabs.
            await Say("Go to my personal Claude.");
            await Until(() => Starts("Claude") && GetForegroundWindow() == firstWindow);
            await Say("Close Claude.");
            Check(await Until(() => GetForegroundWindow() == firstWindow && !Starts("Claude")) && Desk.Windows().Any(w => w.Handle == firstWindow),
                "“close Claude” closed the Claude tab and left the window with its other tabs: " + Title());
            host.Settings.AccountNames.Clear();
            PostMessageW(secondWindow, 0x0112, new IntPtr(0xF060), IntPtr.Zero);
            if (firstWindow != page.Handle) PostMessageW(firstWindow, 0x0112, new IntPtr(0xF060), IntPtr.Zero);
            await Task.Delay(500);
        }

        PostMessageW(page.Handle, 0x0112, new IntPtr(0xF060), IntPtr.Zero);
        window.Close();
        return allOk;
    }

    /// <summary>A picture of the whole screen, as someone would see it.</summary>
    private static void Screen(string path)
    {
        var b = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
        using var bmp = new System.Drawing.Bitmap(b.Width, b.Height);
        using (var g = System.Drawing.Graphics.FromImage(bmp)) g.CopyFromScreen(b.Location, System.Drawing.Point.Empty, b.Size);
        bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }

    /// <summary>Keys as if from a keyboard (not marked as Dilo's own).</summary>
    /// <summary>A mouse button pressed or let go, as if by hand (not marked as Dilo's own).</summary>
    private static void SendMouse(uint flags)
    {
        var i = Mouse(flags);
        i.u.mi.dwExtraInfo = IntPtr.Zero;
        Send(i);
    }

    private static void SendKeys(params (ushort Vk, bool Up)[] keys)
    {
        var inputs = keys.Select(k =>
        {
            var i = Key(k.Vk, k.Up);
            i.u.ki.dwExtraInfo = IntPtr.Zero;
            return i;
        }).ToArray();
        Send(inputs);
    }

    private static async Task<bool> ScreenshotsAsync(string[] args, List<string> lines)
    {
        var dir = Need(args, "--screenshots");
        Directory.CreateDirectory(dir);
        var host = new DiloHost(Arg(args, "--engines"), tray: false);
        host.Dictation.TipsOn = false;
        if (Engines.Find(Arg(args, "--engine")) is { } engine && host.Store.IsInstalled(engine)) await host.LoadAsync(engine);
        if (host.History.Items.Count == 0)
        {
            host.History.Add(new global::Dilo.Core.Storage.Dictation(DateTimeOffset.Now.AddMinutes(-42), "Can we move the review to Thursday afternoon? Ana needs the numbers first.", "OUTLOOK", "parakeet", 5.2, 0.4));
            host.History.Add(new global::Dilo.Core.Storage.Dictation(DateTimeOffset.Now.AddMinutes(-3), "Pushed the fix to Noctera. Let me know if the installer still warns you.", "slack", "parakeet", 4.1, 0.3,
                Heard: "Pushed the fix to no terra. Let me know if the installer still warns you.", FixedBy: "Claude"));
            host.History.Add(new global::Dilo.Core.Storage.Dictation(DateTimeOffset.Now.AddDays(-3), "Old notes from the planning call.", "notepad", "parakeet", 2, 0.2));
            host.History.Archive(host.History.Items[0].Key);
        }
        if (Environment.GetEnvironmentVariable("DILO_CLAUDE") is { Length: > 0 })
        {
            host.Settings.Ai = Dilo.Core.Ai.AiChoice.Claude;
            await host.AiLink.RefreshAsync();
        }
        if (host.Usage.Days.Count == 0)
        {
            var now = DateTime.Now;
            for (var d = 0; d < 9; d++)
                for (var c = 0; c < 6 + d % 4; c++)
                    host.Usage.Add("Claude", null, new Dilo.Core.Ai.TokenCount(45, 22, 3400, 0.0006), now.AddDays(-d));
        }
        host.ShowSettings();
        var window = host.Window!;
        window.TryField.Text = "Pushed the fix to Noctera. Let me know if the installer still warns you.";
        host.Settings.Learned.Add(new Dilo.Core.Text.LearnedFix("Anna", "Ana"));
        host.Raise();
        await Task.Delay(1500);
        window.OpenFirstDictation();
        await Task.Delay(2500); // and the plan's limits, asked for when the window opened
        Save(window.PageElement, Path.Combine(dir, "01-window.png"), "Ink");
        lines.Add($"01-window.png (AI: {host.AiLink.State})");
        Save(window.RootElement, Path.Combine(dir, "00-top.png"), "Ink");
        window.PreviewStart(true);
        await Task.Delay(500);
        Save(window.RootElement, Path.Combine(dir, "00b-get-started.png"), "Ink");
        lines.Add("00b-get-started.png");
        window.PreviewStart(false);
        host.SetReadyInstaller(new Dilo.Core.Updates.AvailableUpdate(new Version(9, 9, 9), "", "", 0, null, "", AppInfo.WhatsNew), "none");
        host.Raise();
        await window.UpdateAsync(); // already downloaded: asks to restart
        await Task.Delay(300);
        Save(window.RootElement, Path.Combine(dir, "00-top-restart.png"), "Ink");
        lines.Add("00-top.png, 00-top-restart.png");

        var pill = host.Pill;
        pill.Listening();
        pill.Freeze(0.75f, writing: false);
        await Task.Delay(300);
        Save((FrameworkElement)pill.Content, Path.Combine(dir, "02-pill-listening.png"), null);
        pill.Writing();
        pill.Freeze(0, writing: true);
        await Task.Delay(300);
        Save((FrameworkElement)pill.Content, Path.Combine(dir, "03-pill-writing.png"), null);
        pill.Listening();
        pill.SetLive("Can we move the review to Thursday afternoon? Ana needs", "the numbers first");
        pill.Freeze(0.6f, writing: false);
        await Task.Delay(300);
        Save((FrameworkElement)pill.Content, Path.Combine(dir, "02b-pill-live.png"), null);
        pill.Listening(command: true);
        pill.Freeze(0.6f, writing: false);
        await Task.Delay(300);
        Save((FrameworkElement)pill.Content, Path.Combine(dir, "02c-pill-command.png"), null);
        pill.SetLive("Go to Claude, to the QoreBit chat and", "type hello world");
        await Task.Delay(300);
        Save((FrameworkElement)pill.Content, Path.Combine(dir, "02d-pill-command-live.png"), null);
        pill.Listening(command: true, "Command. Press Ctrl + Tab again when you're done");
        pill.Freeze(0.6f, writing: false);
        await Task.Delay(300);
        Save((FrameworkElement)pill.Content, Path.Combine(dir, "02e-pill-press-again.png"), null);
        var heardText = "Pushed the fix to no terra. Let me know if the installer still warns you.";
        var typedText = "Pushed the fix to Noctera. Let me know if the installer still warns you.";
        pill.Review(Dilo.Core.Text.Changes.Compare(heardText, typedText), new Pill.ReviewActions(
            p => Dilo.Core.Text.Alternatives.For(p, ["Noctera", "Dilo"]), (_, _) => Task.FromResult<IReadOnlyList<Dilo.Core.Text.Piece>?>(null), _ => { }, _ => false, () => { }), 30);
        await Task.Delay(300);
        Save((FrameworkElement)pill.Content, Path.Combine(dir, "06-pill-review.png"), null);
        pill.Expand();
        await Task.Delay(300);
        Save((FrameworkElement)pill.Content, Path.Combine(dir, "06b-pill-review-open.png"), null);
        pill.Choose(4);
        await Task.Delay(300);
        Save((FrameworkElement)pill.Content, Path.Combine(dir, "07-pill-word.png"), null);
        pill.Writing("Polishing");
        pill.Freeze(0, writing: true);
        await Task.Delay(300);
        Save((FrameworkElement)pill.Content, Path.Combine(dir, "03b-pill-polishing.png"), null);
        pill.Message("Copied. That app runs as administrator, so press Ctrl + V to paste it.", 10);
        await Task.Delay(300);
        Save((FrameworkElement)pill.Content, Path.Combine(dir, "04-pill-message.png"), null);
        // What an update shows when Dilo comes back.
        var news = new WhatsNewWindow(AppInfo.Version.ToString(), AppInfo.Latest, () => { });
        news.Show();
        await Task.Delay(400);
        Save((FrameworkElement)news.Content, Path.Combine(dir, "20-whats-new.png"), null);
        lines.Add($"What's new: {AppInfo.Latest.Count} lines");
        news.Close();
        // A long one is shown whole, on as many lines as it takes.
        pill.Message("Dilo didn't find the “QoreBit” chat in Claude, so nothing was sent. Your words are in Dilo's transcript.", 10);
        await Task.Delay(300);
        Save((FrameworkElement)pill.Content, Path.Combine(dir, "04b-pill-long-message.png"), null);
        // A short "delete …" that named nothing in the text: said, with one thing to click.
        pill.Offer("Dilo didn't find “next week” here, so nothing was changed.", "Type it instead", () => { }, 10);
        await Task.Delay(300);
        Save((FrameworkElement)pill.Content, Path.Combine(dir, "04c-pill-offer.png"), null);
        pill.Done();
        await Task.Delay(300);
        Save((FrameworkElement)pill.Content, Path.Combine(dir, "05-pill-done.png"), null);
        // Hands-free, between commands: that it hears, and what it made of the last thing said.
        pill.HideNow();
        foreach (var (name, text) in new[] { ("08-hands-free", "Hands-free"), ("08b-hands-free-hearing", "Hands-free · hearing you…"),
            ("08c-hands-free-done", "✓ “Go to Chrome.”"), ("08d-hands-free-not", "Not a command: “The weather was lovely for the w…”") })
        {
            pill.Rest(text);
            await Task.Delay(300);
            Save((FrameworkElement)pill.Content, Path.Combine(dir, name + ".png"), null);
        }
        pill.Rest(null);
        lines.Add("pill pictures saved");
        return true;
    }

    /// <summary>Draws an element at twice its size into a PNG. Without a background, the whole (see-through) window it
    /// sits in is drawn on a grey ground, shadow included, the way it looks on a desktop.</summary>
    private static void Save(FrameworkElement element, string path, string? background)
    {
        Visual source = element;
        if (background is null && Window.GetWindow(element) is { } window) { window.UpdateLayout(); source = window; element = window; }
        element.UpdateLayout();
        var w = Math.Max(1, element.ActualWidth);
        var h = Math.Max(1, element.ActualHeight);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var ground = background is null ? new SolidColorBrush(Color.FromRgb(0x2A, 0x2D, 0x34)) : (Brush)Application.Current.FindResource(background);
            dc.DrawRectangle(ground, null, new Rect(0, 0, w, h));
            if (source is Window)
            {
                // A whole window: drawn as it is, shadow and all.
                var picture = new RenderTargetBitmap((int)(w * 2), (int)(h * 2), 192, 192, PixelFormats.Pbgra32);
                picture.Render(source);
                dc.DrawImage(picture, new Rect(0, 0, w, h));
            }
            else
            {
                // A part of a window (the page): drawn from its own top-left, however far it scrolls.
                dc.DrawRectangle(new VisualBrush(element) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top,
                    ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, w, h) }, null, new Rect(0, 0, w, h));
            }
        }
        var bmp = new RenderTargetBitmap((int)(w * 2), (int)(h * 2), 192, 192, PixelFormats.Pbgra32);
        bmp.Render(visual);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bmp));
        using var f = File.Create(path);
        png.Save(f);
    }
}
