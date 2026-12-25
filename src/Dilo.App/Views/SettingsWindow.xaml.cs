using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Dilo.App.Dictation;
using Dilo.App.Platform;
using Dilo.Core.Ai;
using Dilo.Core.Speech;
using Dilo.Core.Storage;

namespace Dilo.App.Views;

/// <summary>Dilo's one window: try it, pick and download the voice engine, the talk key, the microphone, the transcript and options.</summary>
public partial class SettingsWindow : Window
{
    private readonly DiloHost _host;
    private bool _loading;
    private bool _comparing;
    private bool _updating;

    internal SettingsWindow(DiloHost host)
    {
        _host = host;
        InitializeComponent();
        SourceInitialized += (_, _) => DarkTitleBar();
        TryBox.TextChanged += (_, _) => TryPlaceholder.Visibility = TryBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

        Bind(CommandsBox, () => _host.Settings.VoiceCommands, v => _host.Settings.VoiceCommands = v);
        Bind(HandsFreeBox, () => _host.Settings.HandsFree, v => _host.SetHandsFree(v));
        Bind(LiveWordsBox, () => _host.Settings.LiveWords, v => _host.Settings.LiveWords = v);
        Bind(ReviewBox, () => _host.Settings.ReviewAfter, v => _host.Settings.ReviewAfter = v);
        Bind(LearnEditsBox, () => _host.Settings.LearnFromEdits, v => _host.Settings.LearnFromEdits = v);
        Bind(AiContextBox, () => _host.Settings.AiSeesContext, v => _host.Settings.AiSeesContext = v);
        WordBox.TextChanged += (_, _) => WordPlaceholder.Visibility = WordBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        WordBox.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) { AddWord(); e.Handled = true; } };
        SnippetCueBox.TextChanged += (_, _) => SnippetCuePlaceholder.Visibility = SnippetCueBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        SnippetTextBox.TextChanged += (_, _) => SnippetTextPlaceholder.Visibility = SnippetTextBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        SnippetCueBox.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) { SnippetTextBox.Focus(); e.Handled = true; } };
        Bind(KeepHistory, () => _host.Settings.KeepHistory, v => _host.Settings.KeepHistory = v);
        Bind(SpaceAfter, () => _host.Settings.SpaceAfter, v => _host.Settings.SpaceAfter = v);
        Bind(RestoreClipboard, () => _host.Settings.RestoreClipboard, v => _host.Settings.RestoreClipboard = v);
        Bind(PlaySounds, () => _host.Settings.Sounds, v => _host.Settings.Sounds = v);
        Bind(TipsBox, () => _host.Settings.Tips, v => _host.Settings.Tips = v);
        Bind(PausedBox, () => _host.Settings.Paused, v => _host.SetPaused(v));
        Bind(StartWithWindowsBox, () => SafeStartWithWindows(), v =>
        {
            try { StartWithWindows.Set(v); } catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException) { Log.Write("startup", e); }
        });

        VersionText.Text = $"Dilo by Noctera · {AppInfo.VersionText}";
        WhatsNewText.Text = string.Join("\n", AppInfo.Latest);
        _host.Changed += Refresh;
        Closed += (_, _) =>
        {
            _host.Changed -= Refresh;
            if (_host.Hook.IsRecording) _host.Hook.StopRecording();
        };
        BuildKeys();
        BuildMics();
        BuildAiChoices();
        BuildModels();
        BuildCommands();
        BuildPlaces();
        Refresh();

        if (!_host.Settings.Welcomed)
        {
            _host.Settings.Welcomed = true;
            _host.SaveSettings();
        }
    }

    private static bool SafeStartWithWindows()
    {
        try { return StartWithWindows.IsOn; } catch (System.Security.SecurityException) { return false; }
    }

    private void Bind(CheckBox box, Func<bool> get, Action<bool> set)
    {
        box.IsChecked = get();
        box.Click += (_, _) =>
        {
            if (_loading) return;
            set(box.IsChecked == true);
            _host.SaveSettings();
            _host.Raise();
        };
    }

    /// <summary>Shows the host's current state everywhere on the page.</summary>
    private void Refresh()
    {
        _loading = true;
        try
        {
            var s = _host.Settings;
            var key = s.TalkKeyName;
            var commandKey = s.CommandShortcut.Name;
            Lead.Text = $"Hold {key} and talk to write: your words are typed wherever you're writing. Hold {commandKey} and say what to do: Dilo clicks, opens and moves about for you."
                + (s.SendKey ? $" Hold {s.SendShortcut.Name} and talk to {s.SendTo} from any window." : "");
            DictateKeyTitle.Text = $"Dictation key: {key}";
            // Which of the keys still work with an app run as administrator in front (Windows hides the keyboard from Dilo there).
            var keys = new[] { _host.Hook.Shortcut, _host.Hook.CommandShortcut, _host.Hook.SendShortcut }.Where(k => k is not null).Select(k => k!).ToList();
            var work = keys.Where(Platform.TalkKeyHook.WorksOverAdminApps).Select(k => k.Name).ToList();
            var dont = keys.Where(k => !Platform.TalkKeyHook.WorksOverAdminApps(k)).Select(k => k.Name).ToList();
            AdminAppsNote.Text = Platform.Elevation.IsElevated
                ? "Dilo runs with administrator rights, so your keys, typing and clicks also work in apps that run as administrator (Afina, Task Manager). What Dilo opens for you gets your own rights, not administrator ones."
                : "Apps that run as administrator (Afina, Task Manager): Windows hides the keyboard from Dilo while one is in front. "
                + (work.Count > 0 ? $"{string.Join(" and ", work)} still work{(work.Count == 1 ? "s" : "")} there: press once to start and once more to finish (Windows doesn't tell Dilo when you let go). " : "")
                + (dont.Count > 0 ? $"{string.Join(" and ", dont)} can't be caught there; a shortcut with an ordinary key in it, like Ctrl + Tab or F9, can. " : "")
                + "Dilo can listen there, but Windows doesn't let it type or click in such an app.";
            CommandKeyTitle.Text = $"Command key: {commandKey}";
            TryHint.Text = _host.Listener.Engine is null ? "First get Dilo's voice (step 1 above). Then: click in the box, hold " + key + " and say a sentence."
                : $"Click in the box, hold {key} and say a sentence. Let go, and it's typed.";
            ShowStart();
            TryPlaceholder.Text = "Your words will appear here.";
            PausedBox.IsChecked = s.Paused;

            var download = _host.Downloads.Values.FirstOrDefault();
            (StatusText.Text, StatusDot.Fill) = s.Paused ? ("Paused", Brush("Muted"))
                : _host.Listener.Engine is { } e ? ($"Ready · {e.Name}", Brush("Sage"))
                : _host.Loading is { } l ? ($"Getting {l.Name} ready", Brush("Gold"))
                : download is not null ? ($"Downloading {download.Progress.Fraction:P0}", Brush("Gold"))
                : ("Needs a voice engine", Brush("Rose"));

            ProblemCard.Visibility = _host.EngineProblem is null ? Visibility.Collapsed : Visibility.Visible;
            ProblemText.Text = _host.EngineProblem ?? "";

            ShowUpdate();

            BuildEngines();
            BuildHistory();
            BuildWords();
            BuildLearned();
            ShowAi();
            ShowUsage();
            foreach (RadioButton r in PlacePanel.Children) r.IsChecked = (PillPlace)r.Tag == s.PillPlace;
            CommandsBox.IsChecked = s.VoiceCommands;
            HandsFreeBox.IsChecked = s.HandsFree;
            var installed = _host.Store.Installed.Count(x => !x.Hidden);
            if (!_comparing)
            {
                CompareHint.Text = installed >= 2
                    ? "Say a few sentences; each engine writes what it heard, and how long it took."
                    : "Download both engines to compare them. One works too: see what it hears and how fast.";
                CompareButton.IsEnabled = installed >= 1;
            }
            foreach (RadioButton r in KeysPanel.Children) r.IsChecked = (TalkKey)r.Tag == s.TalkKey;
            var commanding = s.CommandShortcut;
            foreach (RadioButton r in CommandKeysPanel.Children)
            {
                // A key the dictation shortcut already uses isn't on offer.
                if (r.Tag is Dilo.Core.Input.Shortcut preset)
                {
                    r.IsEnabled = DiloSettings.Clash(s.Shortcut, preset) is null;
                    r.IsChecked = preset.Equals(commanding);
                }
                else r.IsChecked = !DiloSettings.CommandPresets.Contains(commanding);
            }
            var sending = s.SendShortcut;
            foreach (RadioButton r in SendKeysPanel.Children)
            {
                if (r.Tag is Dilo.Core.Input.Shortcut preset)
                {
                    r.IsEnabled = SendClash(preset) is null;
                    r.IsChecked = preset.Equals(sending);
                }
                else r.IsChecked = !DiloSettings.SendPresets.Contains(sending);
            }
            SendKeyTitle.Text = s.SendKey ? $"Send key: {sending.Name}" : "Send key: off";
            SendKeyNote.Text = $"What you say is written in your {s.SendTo} chat and sent, and you're put back where you were. You never leave the window you're working in.";
            if (!SendToBox.IsKeyboardFocused) SendToBox.Text = s.SendTo;
            if (!SendChatBox.IsKeyboardFocused) SendChatBox.Text = s.SendChat;
            SendEnterBox.IsChecked = s.SendEnter;
            SendReturnBox.IsChecked = s.SendReturn;
            NumbersOnHoldBox.IsChecked = s.NumbersOnHold;
            LearnHabitsBox.IsChecked = s.LearnHabits;
            FillHabits();
            FillWeek();
            FillSnippets();
            SendOnBox.IsChecked = s.SendKey;
            if (!_host.Hook.IsRecording) { ShowOwnShortcut(); ShowOwnCommandShortcut(); ShowOwnSendShortcut(); }
            KeepHistory.IsChecked = s.KeepHistory;
        }
        finally { _loading = false; }
    }

    private Brush Brush(string key) => (Brush)FindResource(key);

    private void BuildEngines()
    {
        EnginesPanel.Children.Clear();
        foreach (var engine in Engines.Offered)
            EnginesPanel.Children.Add(EngineRow(engine));
    }

    private FrameworkElement EngineRow(EngineInfo engine)
    {
        var inUse = _host.Listener.Engine?.Id == engine.Id;
        var installed = _host.Store.IsInstalled(engine);
        var loading = _host.Loading?.Id == engine.Id;
        _host.Downloads.TryGetValue(engine.Id, out var download);

        var row = new Border
        {
            BorderBrush = Brush(inUse ? "Gold" : "Hairline"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5),
            Background = Brush(inUse ? "GoldWash" : "PanelRaised"), Padding = new Thickness(16, 14, 16, 14), Margin = new Thickness(0, 0, 0, 10),
        };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Child = grid;

        var text = new StackPanel();
        var title = new StackPanel { Orientation = Orientation.Horizontal };
        title.Children.Add(new TextBlock { Text = engine.Name, Style = (Style)FindResource("H3") });
        title.Children.Add(new Border
        {
            Style = (Style)FindResource("Badge"), Margin = new Thickness(10, 2, 0, 0),
            Child = new TextBlock { Text = engine.Tagline, FontFamily = (FontFamily)FindResource("Sans"), FontSize = 10.5, Foreground = Brush("GoldLight") },
        });
        text.Children.Add(title);
        text.Children.Add(new TextBlock { Text = engine.Description, Style = (Style)FindResource("BodyText"), Margin = new Thickness(0, 4, 0, 0) });
        grid.Children.Add(text);

        var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18, 0, 0, 0), MinWidth = 150 };
        Grid.SetColumn(right, 1);
        grid.Children.Add(right);

        if (download is not null)
        {
            var p = download.Progress;
            right.Children.Add(new TextBlock
            {
                Text = p.Stage == "Downloading" ? $"Downloading {p.Fraction:P0} · {p.Done / 1_000_000:0} of {p.Total / 1_000_000:0} MB" : $"{p.Stage}…",
                Style = (Style)FindResource("Small"), Foreground = Brush("Text"),
            });
            right.Children.Add(new ProgressBar { Style = (Style)FindResource("Meter"), Value = p.Fraction, Margin = new Thickness(0, 8, 0, 6) });
            var cancel = new Button { Content = "Stop", Style = (Style)FindResource("LinkButton"), HorizontalAlignment = HorizontalAlignment.Right };
            cancel.Click += (_, _) => download.Cancel.Cancel();
            right.Children.Add(cancel);
        }
        else if (loading)
        {
            right.Children.Add(new TextBlock { Text = "Getting it ready…", Style = (Style)FindResource("Small"), Foreground = Brush("Text"), HorizontalAlignment = HorizontalAlignment.Right });
        }
        else if (inUse)
        {
            right.Children.Add(new Border
            {
                Style = (Style)FindResource("Badge"), HorizontalAlignment = HorizontalAlignment.Right, Background = Brush("Gold"),
                Child = new TextBlock { Text = "In use", FontFamily = (FontFamily)FindResource("Sans"), FontSize = 11.5, FontWeight = FontWeights.Medium, Foreground = Brush("Ink") },
            });
        }
        else if (installed)
        {
            var use = new Button { Content = "Use this", Style = (Style)FindResource("GhostButton"), HorizontalAlignment = HorizontalAlignment.Right };
            use.Click += async (_, _) => await _host.LoadAsync(engine);
            var remove = new Button { Content = "Remove", Style = (Style)FindResource("LinkButton"), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
            remove.Click += (_, _) => _host.Remove(engine);
            right.Children.Add(use);
            right.Children.Add(remove);
        }
        else
        {
            var first = !_host.Listener.Ready && _host.Loading is null && engine == Engines.Default;
            var get = new Button
            {
                Content = $"Download · {engine.DownloadSize}",
                Style = (Style)FindResource(first ? "GoldButton" : "GhostButton"),
                HorizontalAlignment = HorizontalAlignment.Right,
            };
            get.Click += async (_, _) => await _host.DownloadAsync(engine);
            right.Children.Add(get);
            if (first)
                right.Children.Add(new TextBlock { Text = "Recommended", Style = (Style)FindResource("Small"), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 6, 0, 0) });
        }
        return row;
    }

    private TextBlock _ownName = null!, _ownNote = null!;
    private Button _ownRecord = null!;

    private void BuildKeys()
    {
        var choices = new (TalkKey Key, string Note)[]
        {
            (TalkKey.CtrlWin, "Recommended. Hold both, with either hand. Windows shortcuts like Ctrl + Win + D still work."),
            (TalkKey.RightAlt, "One key. While Dilo runs, Right Alt stops working as Alt (and as AltGr)."),
            (TalkKey.RightCtrl, "One key. While Dilo runs, Right Ctrl stops working as Ctrl."),
            (TalkKey.F8, "One key. While Dilo runs, apps don't see F8."),
        };
        foreach (var (key, note) in choices)
        {
            var content = new StackPanel();
            content.Children.Add(new TextBlock { Text = DiloSettings.Describe(key), Style = (Style)FindResource("Strong") });
            content.Children.Add(new TextBlock { Text = note, Style = (Style)FindResource("Small") });
            var r = new RadioButton { Style = (Style)FindResource("Choice"), Content = content, Tag = key, GroupName = "talk" };
            r.Checked += (_, _) => { if (!_loading && _host.Settings.TalkKey != key) _host.SetTalkKey(key); };
            KeysPanel.Children.Add(r);
        }

        // Your own shortcut: Record, press the keys together, let go.
        var own = new Grid();
        own.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        own.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        _ownName = new TextBlock { Style = (Style)FindResource("Strong") };
        _ownNote = new TextBlock { Style = (Style)FindResource("Small"), TextWrapping = TextWrapping.Wrap };
        text.Children.Add(_ownName);
        text.Children.Add(_ownNote);
        own.Children.Add(text);
        _ownRecord = new Button { Style = (Style)FindResource("GhostButton"), Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        _ownRecord.Click += (_, _) => RecordOwnShortcut();
        Grid.SetColumn(_ownRecord, 1);
        own.Children.Add(_ownRecord);
        var ownChoice = new RadioButton { Style = (Style)FindResource("Choice"), Content = own, Tag = TalkKey.Custom, GroupName = "talk", HorizontalContentAlignment = HorizontalAlignment.Stretch };
        ownChoice.Checked += (_, _) =>
        {
            if (_loading || _host.Settings.TalkKey == TalkKey.Custom) return;
            if (OwnShortcut is null) RecordOwnShortcut();
            else _host.SetTalkKey(TalkKey.Custom);
        };
        KeysPanel.Children.Add(ownChoice);
        ShowOwnShortcut();
        DictateKeyChange.Click += (_, _) => Toggle(KeysPanel, DictateKeyChange);
        CommandKeyChange.Click += (_, _) => Toggle(CommandKeysPanel, CommandKeyChange);
        BuildCommandKeys();
        SendKeyChange.Click += (_, _) => Toggle(SendKeysPanel, SendKeyChange);
        BuildSendKeys();
        // Where the send key writes: saved as soon as the box is left.
        void Keep()
        {
            if (_loading) return;
            var s = _host.Settings;
            var to = SendToBox.Text.Trim() is { Length: > 0 } t ? t : "Claude";
            if (to == s.SendTo && SendChatBox.Text.Trim() == s.SendChat) return;
            (s.SendTo, s.SendChat) = (to, SendChatBox.Text.Trim());
            _host.SaveSettings();
            Refresh();
        }
        // Also when the window is left or closed with the cursor still in the box, and on Enter.
        foreach (var box in new[] { SendToBox, SendChatBox })
        {
            box.LostFocus += (_, _) => Keep();
            box.LostKeyboardFocus += (_, _) => Keep();
            box.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) Keep(); };
        }
        Closing += (_, _) => Keep();
        // A headset plugged in since: the list is read again each time the window comes to the front.
        Activated += (_, _) => { try { BuildMics(); } catch (Exception e) { Log.Write("microphones", e); } };
        Closed += (_, _) =>
        {
            // The first time: closing the window isn't quitting, and people look for where Dilo went.
            if (_host.Settings.ToldAboutTray) return;
            _host.Settings.ToldAboutTray = true;
            _host.SaveSettings();
            _host.Tray?.Notify("Dilo is still here", $"It keeps listening for {_host.Settings.TalkKeyName}. Find it by the clock (behind the ^ arrow); right-click it to quit.");
        };
        Deactivated += (_, _) => Keep();
        SendEnterBox.Click += (_, _) => { _host.Settings.SendEnter = SendEnterBox.IsChecked == true; _host.SaveSettings(); };
        SendReturnBox.Click += (_, _) => { _host.Settings.SendReturn = SendReturnBox.IsChecked == true; _host.SaveSettings(); };
        NumbersOnHoldBox.Click += (_, _) => { _host.Settings.NumbersOnHold = NumbersOnHoldBox.IsChecked == true; _host.SaveSettings(); };
        LearnHabitsBox.Click += (_, _) => { _host.Settings.LearnHabits = LearnHabitsBox.IsChecked == true; _host.SaveSettings(); FillHabits(); };
        SendOnBox.Click += (_, _) => _host.SetSendKey(on: SendOnBox.IsChecked == true);
    }

    private static void Toggle(Panel choices, Button button)
    {
        var open = choices.Visibility != Visibility.Visible;
        choices.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        button.Content = open ? "Done" : "Change";
    }

    private TextBlock _ownSendName = null!, _ownSendNote = null!;
    private Button _ownSendRecord = null!;

    /// <summary>Why these keys can't be the send key beside the other two; null when they can.</summary>
    private string? SendClash(Dilo.Core.Input.Shortcut s) => DiloSettings.Clash(_host.Settings.Shortcut, s) ?? DiloSettings.Clash(_host.Settings.CommandShortcut, s);

    /// <summary>The send key: the same kind of choices as the other two, and never the same keys.</summary>
    private void BuildSendKeys()
    {
        var notes = new[]
        {
            "Recommended. Windows shortcuts like Win + Shift + S still work.",
            "Hold all three.",
            "One key. While Dilo runs, Right Alt stops working as Alt (and as AltGr).",
            "One key. While Dilo runs, apps don't see F7.",
            "The mouse's middle button (the wheel). Hold it down to talk; a quick click still works as a click.",
        };
        for (var i = 0; i < DiloSettings.SendPresets.Count; i++)
        {
            var preset = DiloSettings.SendPresets[i];
            var content = new StackPanel();
            content.Children.Add(new TextBlock { Text = preset.Name, Style = (Style)FindResource("Strong") });
            content.Children.Add(new TextBlock { Text = notes[i], Style = (Style)FindResource("Small") });
            var r = new RadioButton { Style = (Style)FindResource("Choice"), Content = content, Tag = preset, GroupName = "send" };
            r.Checked += (_, _) => { if (!_loading && !_host.Settings.SendShortcut.Equals(preset)) _host.SetSendKey(preset); };
            SendKeysPanel.Children.Add(r);
        }

        var own = new Grid();
        own.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        own.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        _ownSendName = new TextBlock { Style = (Style)FindResource("Strong") };
        _ownSendNote = new TextBlock { Style = (Style)FindResource("Small"), TextWrapping = TextWrapping.Wrap };
        text.Children.Add(_ownSendName);
        text.Children.Add(_ownSendNote);
        own.Children.Add(text);
        _ownSendRecord = new Button { Style = (Style)FindResource("GhostButton"), Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        _ownSendRecord.Click += (_, _) => RecordOwnSendShortcut();
        Grid.SetColumn(_ownSendRecord, 1);
        own.Children.Add(_ownSendRecord);
        var ownChoice = new RadioButton { Style = (Style)FindResource("Choice"), Content = own, Tag = "own", GroupName = "send", HorizontalContentAlignment = HorizontalAlignment.Stretch };
        ownChoice.Checked += (_, _) =>
        {
            if (_loading) return;
            if (OwnSendShortcut is not { } mine) RecordOwnSendShortcut();
            else if (!_host.Settings.SendShortcut.Equals(mine)) _host.SetSendKey(mine);
        };
        SendKeysPanel.Children.Add(ownChoice);
        ShowOwnSendShortcut();
    }

    /// <summary>The person's own send shortcut, if they recorded one that still works beside the other two keys.</summary>
    private Dilo.Core.Input.Shortcut? OwnSendShortcut =>
        _host.Settings.CustomSendShortcut is { Length: > 0 } keys && new Dilo.Core.Input.Shortcut(keys) is { Problem: null } s
            && SendClash(s) is null ? s : null;

    private void ShowOwnSendShortcut(string? note = null, bool problem = false)
    {
        var own = OwnSendShortcut;
        _ownSendName.Text = own is null ? "Your own shortcut" : $"Your own shortcut: {own.Name}";
        _ownSendNote.Text = note ?? (own is null
            ? "Any keys you like that aren't your other two. Press Record, then press them together."
            : "Press Record to change it.");
        _ownSendNote.Foreground = Brush(problem ? "Rose" : "Muted");
        _ownSendRecord.Content = own is null ? "Record" : "Change";
        _ownSendRecord.IsEnabled = true;
    }

    private void RecordOwnSendShortcut()
    {
        _ownSendRecord.Content = "Listening…";
        _ownSendRecord.IsEnabled = false;
        _ownSendNote.Text = "Press your keys together now, then let go. A mouse button works too: the middle one, or a side one. (Esc to stop.)";
        _ownSendNote.Foreground = Brush("Gold");
        _host.Hook.Record(shortcut =>
        {
            if (shortcut is null) { Refresh(); return; }
            if ((shortcut.Problem ?? SendClash(shortcut)) is { } problem)
            {
                Refresh();
                ShowOwnSendShortcut($"{shortcut.Name}: {problem}", problem: true);
                return;
            }
            _host.SetSendKey(shortcut, own: true);
            ShowOwnSendShortcut($"Saved. Hold {shortcut.Name} and say your message.");
        });
    }

    private TextBlock _ownCommandName = null!, _ownCommandNote = null!;
    private Button _ownCommandRecord = null!;

    /// <summary>The command key: the same kind of choices as the dictation key, and never the same keys.</summary>
    private void BuildCommandKeys()
    {
        var notes = new[]
        {
            "Recommended. Right beside Ctrl + Win, so one hand reaches both.",
            "Hold both. Shortcuts like Ctrl + Alt + Del still work.",
            "One key. While Dilo runs, Right Ctrl stops working as Ctrl.",
            "One key. While Dilo runs, apps don't see F9.",
            "The mouse's middle button (the wheel). Hold it down to talk; a quick click still works as a click.",
        };
        for (var i = 0; i < DiloSettings.CommandPresets.Count; i++)
        {
            var preset = DiloSettings.CommandPresets[i];
            var content = new StackPanel();
            content.Children.Add(new TextBlock { Text = preset.Name, Style = (Style)FindResource("Strong") });
            content.Children.Add(new TextBlock { Text = notes[i], Style = (Style)FindResource("Small") });
            var r = new RadioButton { Style = (Style)FindResource("Choice"), Content = content, Tag = preset, GroupName = "command" };
            r.Checked += (_, _) => { if (!_loading && !_host.Settings.CommandShortcut.Equals(preset)) _host.SetCommandKey(preset); };
            CommandKeysPanel.Children.Add(r);
        }

        var own = new Grid();
        own.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        own.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        _ownCommandName = new TextBlock { Style = (Style)FindResource("Strong") };
        _ownCommandNote = new TextBlock { Style = (Style)FindResource("Small"), TextWrapping = TextWrapping.Wrap };
        text.Children.Add(_ownCommandName);
        text.Children.Add(_ownCommandNote);
        own.Children.Add(text);
        _ownCommandRecord = new Button { Style = (Style)FindResource("GhostButton"), Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        _ownCommandRecord.Click += (_, _) => RecordOwnCommandShortcut();
        Grid.SetColumn(_ownCommandRecord, 1);
        own.Children.Add(_ownCommandRecord);
        var ownChoice = new RadioButton { Style = (Style)FindResource("Choice"), Content = own, Tag = "own", GroupName = "command", HorizontalContentAlignment = HorizontalAlignment.Stretch };
        ownChoice.Checked += (_, _) =>
        {
            if (_loading) return;
            if (OwnCommandShortcut is not { } mine) RecordOwnCommandShortcut();
            else if (!_host.Settings.CommandShortcut.Equals(mine)) _host.SetCommandKey(mine);
        };
        CommandKeysPanel.Children.Add(ownChoice);
        ShowOwnCommandShortcut();
    }

    /// <summary>The person's own command shortcut, if they recorded one that still works beside the dictation key.</summary>
    private Dilo.Core.Input.Shortcut? OwnCommandShortcut =>
        _host.Settings.CustomCommandShortcut is { Length: > 0 } keys && new Dilo.Core.Input.Shortcut(keys) is { Problem: null } s
            && DiloSettings.Clash(_host.Settings.Shortcut, s) is null ? s : null;

    private void ShowOwnCommandShortcut(string? note = null, bool problem = false)
    {
        var own = OwnCommandShortcut;
        _ownCommandName.Text = own is null ? "Your own shortcut" : $"Your own shortcut: {own.Name}";
        _ownCommandNote.Text = note ?? (own is null
            ? "Any keys you like that aren't your dictation key. Press Record, then press them together."
            : "Press Record to change it.");
        _ownCommandNote.Foreground = Brush(problem ? "Rose" : "Muted");
        _ownCommandRecord.Content = own is null ? "Record" : "Change";
        _ownCommandRecord.IsEnabled = true;
    }

    private void RecordOwnCommandShortcut()
    {
        _ownCommandRecord.Content = "Listening…";
        _ownCommandRecord.IsEnabled = false;
        _ownCommandNote.Text = "Press your keys together now, then let go. A mouse button works too: the middle one, or a side one. (Esc to stop.)";
        _ownCommandNote.Foreground = Brush("Gold");
        _host.Hook.Record(shortcut =>
        {
            if (shortcut is null) { Refresh(); return; }
            if ((shortcut.Problem ?? DiloSettings.Clash(_host.Settings.Shortcut, shortcut)) is { } problem)
            {
                Refresh();
                ShowOwnCommandShortcut($"{shortcut.Name}: {problem}", problem: true);
                return;
            }
            _host.SetCommandKey(shortcut, own: true);
            ShowOwnCommandShortcut($"Saved. Hold {shortcut.Name} and say what to do.");
        });
    }

    /// <summary>The person's own shortcut, if they recorded one that works.</summary>
    private Dilo.Core.Input.Shortcut? OwnShortcut =>
        _host.Settings.CustomShortcut is { Length: > 0 } keys && new Dilo.Core.Input.Shortcut(keys) is { Problem: null } s ? s : null;

    private void ShowOwnShortcut(string? note = null, bool problem = false)
    {
        var own = OwnShortcut;
        _ownName.Text = own is null ? "Your own shortcut" : $"Your own shortcut: {own.Name}";
        _ownNote.Text = note ?? (own is null
            ? "Any keys you like, such as Ctrl + Shift + Space, Alt + F9 or Caps Lock. Press Record, then press them together."
            : "Press Record to change it.");
        _ownNote.Foreground = Brush(problem ? "Rose" : "Muted");
        _ownRecord.Content = own is null ? "Record" : "Change";
        _ownRecord.IsEnabled = true;
    }

    private void RecordOwnShortcut()
    {
        _ownRecord.Content = "Listening…";
        _ownRecord.IsEnabled = false;
        _ownNote.Text = "Press your keys together now, then let go. A mouse button works too: the middle one, or a side one. (Esc to stop.)";
        _ownNote.Foreground = Brush("Gold");
        _host.Hook.Record(shortcut =>
        {
            if (shortcut is null)
            {
                Refresh(); // puts the choice back on the shortcut in use
                return;
            }
            if (shortcut.Problem is { } problem)
            {
                Refresh();
                ShowOwnShortcut($"{shortcut.Name}: {problem}", problem: true);
                return;
            }
            _host.SetTalkKey(TalkKey.Custom, shortcut);
            ShowOwnShortcut($"Saved. Hold {shortcut.Name} to dictate.");
        });
    }

    private void BuildMics()
    {
        MicsPanel.Children.Clear();
        IReadOnlyList<string> devices;
        try { devices = Microphone.Devices(); } catch (Exception e) { Log.Write("microphones", e); devices = []; }
        var names = new List<string?> { null };
        names.AddRange(devices);
        // A chosen microphone that's unplugged right now still shows, so the choice isn't lost.
        if (_host.Settings.Microphone is { } chosen && !devices.Contains(chosen, StringComparer.OrdinalIgnoreCase)) names.Add(chosen);
        foreach (var name in names)
        {
            var label = name ?? "Windows' default microphone";
            if (name is not null && !devices.Contains(name, StringComparer.OrdinalIgnoreCase)) label += " (not connected)";
            var r = new RadioButton
            {
                Style = (Style)FindResource("Choice"), GroupName = "mic",
                Content = new TextBlock { Text = label, Style = (Style)FindResource("Strong") },
                IsChecked = string.Equals(name, _host.Settings.Microphone, StringComparison.OrdinalIgnoreCase),
            };
            r.Checked += (_, _) => { if (_loading) return; _host.Settings.Microphone = name; _host.SaveSettings(); _host.HandsFree.Refresh(restart: true); };
            MicsPanel.Children.Add(r);
        }
        if (devices.Count == 0)
            MicsPanel.Children.Add(new TextBlock { Text = "Windows doesn't see a microphone right now.", Style = (Style)FindResource("Small"), Margin = new Thickness(0, 4, 0, 0) });
    }

    // ---- Transcript (recent dictations) ----

    private bool _archiveOpen;
    private int _historyShown = 10;
    private readonly HashSet<string> _openItems = [];

    private void BuildHistory()
    {
        var items = _host.History.Items;
        var archived = _host.History.Archived;
        var open = _host.Settings.TranscriptOpen;
        HistoryArrow.Text = open ? "▾" : "▸";
        HistoryCount.Text = items.Count == 0 ? "" : items.Count == 1 ? "1 dictation" : $"{items.Count} dictations";
        HistoryShowHide.Content = open ? "Hide  ▴" : "Show all  ▾";
        HistoryPreview.Text = items.Count == 0 ? "Nothing yet. What you say will be kept here." : $"Latest: {items[0].Text.Replace('\n', ' ')}";
        HistoryPreview.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
        var _historyOpen = open;
        HistoryBody.Visibility = _historyOpen ? Visibility.Visible : Visibility.Collapsed;
        HistoryActions.Visibility = _historyOpen && items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        HistoryEmpty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        HistoryPanel.Children.Clear();
        foreach (var d in items.Take(_historyShown)) HistoryPanel.Children.Add(HistoryRow(d, archived: false));
        var hidden = items.Count - Math.Min(items.Count, _historyShown);
        HistoryMore.Visibility = hidden > 0 ? Visibility.Visible : Visibility.Collapsed;
        HistoryMore.Content = $"Show {Math.Min(hidden, 20)} more ({hidden} not shown)";

        ArchiveToggle.Content = $"{(_archiveOpen ? "▾" : "▸")}  Archive · {archived.Count}";
        ArchiveToggle.IsEnabled = archived.Count > 0;
        ArchiveActions.Visibility = _archiveOpen && archived.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ArchiveScroller.Visibility = _archiveOpen && archived.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ArchivePanel.Children.Clear();
        if (_archiveOpen)
            foreach (var d in archived.Take(200)) ArchivePanel.Children.Add(HistoryRow(d, archived: true));
    }

    /// <summary>
    /// One dictation, folded to a single line behind an arrow; clicking it opens the whole text, what was heard
    /// before the clean-up, and its buttons.
    /// </summary>
    private FrameworkElement HistoryRow(Dilo.Core.Storage.Dictation d, bool archived)
    {
        var open = _openItems.Contains(d.Key);
        var box = new Border
        {
            BorderBrush = Brush(open ? "Gold" : "Hairline"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5),
            Background = Brush("PanelRaised"), Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 0, 6, 6),
        };
        var stack = new StackPanel();
        box.Child = stack;

        var head = new Grid { Cursor = System.Windows.Input.Cursors.Hand, Background = Brushes.Transparent };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.Children.Add(new TextBlock { Text = open ? "▾" : "▸", Foreground = Brush("Gold"), FontSize = 13, Margin = new Thickness(0, 1, 10, 0) });
        var first = new TextBlock
        {
            Text = open ? When(d) : d.Text.Replace('\n', ' '), Style = (Style)FindResource(open ? "Small" : "Strong"),
            TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap, VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(first, 1);
        head.Children.Add(first);
        var copy = new Button { Content = "Copy", Style = (Style)FindResource("LinkButton"), Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        copy.Click += (_, e) => { e.Handled = true; try { Clipboard.SetText(d.Text); copy.Content = "Copied"; } catch (COMException) { } };
        Grid.SetColumn(copy, 2);
        head.Children.Add(copy);
        head.MouseLeftButtonUp += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject o && FindParent<Button>(o) is not null) return;
            if (!_openItems.Remove(d.Key)) _openItems.Add(d.Key);
            BuildHistory();
        };
        stack.Children.Add(head);
        if (!open)
        {
            box.ToolTip = When(d);
            return box;
        }

        stack.Children.Add(new TextBox
        {
            Text = d.Text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, BorderThickness = new Thickness(0), Background = Brushes.Transparent,
            Foreground = Brush("Text"), FontFamily = (FontFamily)FindResource("Sans"), FontSize = 14, Margin = new Thickness(20, 6, 0, 0), Padding = new Thickness(0),
        });
        if (d.Heard is { } heard)
            stack.Children.Add(new TextBlock
            {
                Text = $"Heard: {heard}{(d.FixedBy is null ? "" : $"  ·  fixed by {d.FixedBy}")}", Style = (Style)FindResource("Small"),
                Foreground = Brush("Faint"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(20, 6, 0, 0),
            });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(20, 10, 0, 2) };
        void Add(string label, Action act)
        {
            var b = new Button { Content = label, Style = (Style)FindResource("LinkButton"), Margin = new Thickness(0, 0, 18, 0) };
            b.Click += (_, _) => act();
            buttons.Children.Add(b);
        }
        Add(archived ? "Put back" : "Archive", () => { _openItems.Remove(d.Key); _host.History.Archive(d.Key, !archived); });
        Add("Save to a file", () => SaveToFile([d], "Dilo dictation"));
        Add("Delete", () => { _openItems.Remove(d.Key); _host.History.Delete(d.Key); });
        stack.Children.Add(buttons);
        return box;
    }

    private static string When(Dilo.Core.Storage.Dictation d)
    {
        var when = d.At.Date == DateTimeOffset.Now.Date ? d.At.ToString("h:mm tt") : d.At.ToString("d MMM yyyy, h:mm tt");
        var where = string.IsNullOrEmpty(d.App) ? "" : $" · {d.App}";
        return $"{when}{where} · {d.AudioSeconds:0.#} s of talk, written in {d.TookSeconds:0.0} s";
    }

    private static T? FindParent<T>(DependencyObject o) where T : DependencyObject
    {
        for (var x = o; x is not null; x = x is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(x) : LogicalTreeHelper.GetParent(x))
            if (x is T t) return t;
        return null;
    }

    private void SaveToFile(IReadOnlyList<Dilo.Core.Storage.Dictation> items, string name)
    {
        if (items.Count == 0) return;
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Save dictations", FileName = $"{name} {DateTime.Now:yyyy-MM-dd}.txt",
            Filter = "Text file (*.txt)|*.txt|All files (*.*)|*.*", AddExtension = true, DefaultExt = ".txt",
        };
        if (dialog.ShowDialog(this) != true) return;
        try { File.WriteAllText(dialog.FileName, Dilo.Core.Storage.History.ToText(items)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, "Dilo couldn't save the file: " + e.Message, "Dilo by Noctera");
        }
    }

    private bool Sure(string question) =>
        MessageBox.Show(this, question, "Dilo by Noctera", MessageBoxButton.YesNo, MessageBoxImage.None, MessageBoxResult.No) == MessageBoxResult.Yes;

    private void HistoryToggle_Click(object sender, RoutedEventArgs e)
    {
        _host.Settings.TranscriptOpen = !_host.Settings.TranscriptOpen;
        _host.SaveSettings();
        BuildHistory();
    }
    private void ArchiveToggle_Click(object sender, RoutedEventArgs e) { _archiveOpen = !_archiveOpen; BuildHistory(); }
    private void HistoryMore_Click(object sender, RoutedEventArgs e) { _historyShown += 20; BuildHistory(); }
    private void SaveHistory_Click(object sender, RoutedEventArgs e) => SaveToFile(_host.History.Items, "Dilo dictations");
    private void SaveArchive_Click(object sender, RoutedEventArgs e) => SaveToFile(_host.History.Archived, "Dilo archive");
    private void ArchiveAll_Click(object sender, RoutedEventArgs e) => _host.History.ArchiveAll();

    private void ClearHistory_Click(object sender, RoutedEventArgs e)
    {
        if (Sure($"Delete the {_host.History.Items.Count} dictations in the transcript? Archived ones stay.")) _host.History.Clear();
    }

    private void ClearArchive_Click(object sender, RoutedEventArgs e)
    {
        if (Sure($"Delete the {_host.History.Archived.Count} archived dictations?")) _host.History.Clear(archived: true);
    }

    // ---- Voice commands, the pill's place, what Dilo learned ----

    // ---- AI usage ----

    private PlanLimits? _limits;
    private DateTime _limitsAt;
    private bool _limitsChecking;
    private string? _limitsFor; // the AI and account the limits shown are for

    /// <summary>Today, this week and this month, from the usage Dilo counted on this PC.</summary>
    private void ShowUsage()
    {
        var usage = _host.Usage;
        var periods = new (string Name, UsageTotal Total)[] { ("Today", usage.Today()), ("Since Monday", usage.ThisWeek()), ("This month", usage.ThisMonth()) };
        UsageGrid.Children.Clear();
        for (var i = 0; i < periods.Length; i++)
        {
            var (name, total) = periods[i];
            var cell = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
            cell.Children.Add(new TextBlock { Text = name.ToUpperInvariant(), Style = (Style)FindResource("Eyebrow") });
            cell.Children.Add(new TextBlock { Text = UsageLog.Short(total.Total), Style = (Style)FindResource("H2"), Margin = new Thickness(0, 2, 0, 0) });
            cell.Children.Add(new TextBlock
            {
                Text = $"tokens · {total.Calls} AI {(total.Calls == 1 ? "call" : "calls")}",
                Style = (Style)FindResource("Small"),
            });
            if (UsageLog.Dollars(total) is { } dollars)
                cell.Children.Insert(2, new TextBlock { Text = dollars, Style = (Style)FindResource("Strong"), Foreground = Brush("GoldLight") });
            Grid.SetColumn(cell, i);
            UsageGrid.Children.Add(cell);
        }

        var month = periods[2].Total;
        var ai = _host.Settings.Ai;
        UsageDetail.Text = month.Calls == 0
            ? ai == AiChoice.Off ? "Nothing yet: AI clean-up is off, so Dilo uses no tokens." : "Nothing yet this month. Dilo asks your AI once for each phrase you say."
            : $"This month: {UsageLog.Short(month.Input)} new input, {UsageLog.Short(month.Cached)} reused (Dilo's rules, kept from before, and much cheaper), "
              + $"{UsageLog.Short(month.Output)} written. About {UsageLog.Short(month.Total / Math.Max(1, month.Calls))} a call."
              + (month.CostUsd > 0 ? $" The dollar amounts are Claude's own estimate at API prices. With a Claude plan you aren't charged them; the use counts toward your plan's limits below." : "");
        UsageReset.Visibility = usage.Days.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        var forAccount = $"{ai}/{_host.AiLink.Account.Id}/{_host.AiLink.State}";
        if (forAccount != _limitsFor) { _limits = null; _limitsFor = forAccount; }
        ShowLimits();
        if (_limits is null && !_limitsChecking && _host.AiLink.State == AiState.Ready) _ = CheckLimitsAsync();
    }

    private void ShowLimits()
    {
        var ai = _host.Settings.Ai;
        LimitsCheck.Visibility = ai != AiChoice.Off && _host.AiLink.State == AiState.Ready && !_limitsChecking ? Visibility.Visible : Visibility.Collapsed;
        LimitsPanel.Children.Clear();
        if (ai == AiChoice.Off || _host.AiLink.State != AiState.Ready)
        {
            LimitsTitle.Text = "Your plan's limits";
            LimitsNote.Text = "Connect Claude or ChatGPT above to see how much of your plan is used.";
            return;
        }
        var name = AiConnection.AiName(ai);
        if (_limitsChecking && _limits is null) { LimitsTitle.Text = $"Your {name} plan's limits"; LimitsNote.Text = $"Asking {name}…"; return; }
        if (_limits is not { } limits) { LimitsTitle.Text = $"Your {name} plan's limits"; LimitsNote.Text = ""; return; }

        LimitsTitle.Text = limits.Plan is { } plan ? $"Your {name} {plan} plan's limits" : $"Your {name} plan's limits";
        LimitsNote.Text = limits.Problem ?? $"For everything on this account, not just Dilo. Checked {_limitsAt:h:mm tt}. Checking uses no tokens.";
        foreach (var w in limits.Windows)
        {
            var row = new Grid { Margin = new Thickness(0, 6, 0, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var label = new TextBlock { Text = w.Label, Style = (Style)FindResource("Small"), Foreground = Brush("Text"), VerticalAlignment = VerticalAlignment.Center };
            var meter = new ProgressBar { Style = (Style)FindResource("Meter"), Value = Math.Clamp(w.UsedPercent / 100, 0, 1), VerticalAlignment = VerticalAlignment.Center };
            if (w.UsedPercent >= 80) meter.Foreground = Brush("Rose");
            var resets = w.Resets is { } r ? $" · resets {Resets(r)}" : "";
            var note = new TextBlock { Text = $"{w.UsedPercent:0}% used{resets}", Style = (Style)FindResource("Small"), Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(meter, 1);
            Grid.SetColumn(note, 2);
            row.Children.Add(label);
            row.Children.Add(meter);
            row.Children.Add(note);
            LimitsPanel.Children.Add(row);
        }
    }

    private static string Resets(DateTimeOffset when)
    {
        var local = when.ToLocalTime();
        var today = DateTime.Now.Date;
        return local.Date == today ? local.ToString("h:mm tt")
            : local.Date == today.AddDays(1) ? "tomorrow " + local.ToString("h:mm tt")
            : local.ToString("ddd h:mm tt");
    }

    private async Task CheckLimitsAsync()
    {
        _limitsChecking = true;
        ShowLimits();
        var asked = _limitsFor;
        try
        {
            var limits = await _host.AiLink.LimitsAsync();
            if (asked == _limitsFor) { _limits = limits; _limitsAt = DateTime.Now; }
        }
        finally
        {
            _limitsChecking = false;
            ShowLimits();
        }
    }

    private void LimitsCheck_Click(object sender, RoutedEventArgs e) => _ = CheckLimitsAsync();

    private void UsageReset_Click(object sender, RoutedEventArgs e)
    {
        if (!Sure("Start counting AI usage from zero? This only clears Dilo's own counts on this PC.")) return;
        _host.Usage.Clear();
    }

    private void BuildCommands()
    {
        var list = new (string Say, string Does)[]
        {
            ("“Scratch that”, “Delete that”", "Removes what you just dictated, or the text you have selected."),
            ("“Delete” and the words: “Delete tomorrow morning”", "Read out what Dilo got wrong and it's taken out. Close is enough. Also “remove …”, “take out …”, and “delete the part about …”."),
            ("“I said Henderson, not Anderson”, “Change Monday to Tuesday”", "Puts the right words in place of the wrong ones."),
            ("“Delete the last three words”, “Delete the last sentence”, “Delete the whole paragraph”", "Takes out just that part."),
            ("“Delete everything from … to …”", "Say the first and last word of the part to take out, anywhere in the box, before or after the cursor. Also “delete everything after …”, “delete the word …” and “from the highlighted word to …”. Close is enough: Dilo finds “Claude” when it heard “cloud”. If none of those words are there, Dilo types what you said instead."),
            ("“Undo that”", "Puts back what was there before the last rewrite or deletion, or removes what you just dictated."),
            ("“New line”, “New paragraph”", "Said between sentences, they start a new line or paragraph."),
            ("“Question mark”, “Exclamation point”", "Types the symbol. Said on its own, it replaces the full stop you just dictated."),
            ("“Press enter”, “Send it”", "On their own, they press Enter. At the end of a dictation (“…press enter”, or just “Enter” after a pause), Dilo types the words, then presses Enter: handy for sending a chat message. Sound-alikes at the end (“hanser”, “answer”, “hunter”) count too, unless they're in Your words."),
            ("“Press tab”", "Presses Tab, to move to the next box."),
            ("“Delete all”, “Clear everything”", "Empties the box you're writing in. Ctrl + Z brings it back in most apps."),
            ("“Make it more formal”, “Make it shorter”", "Rewrites the text you selected, or what you just dictated. Needs AI clean-up."),
            ("“Fix the grammar”, “Turn it into a list”, “Capitalize that”", "Any short instruction like these works too, and so does “Translate it to Spanish”. The pill offers Undo."),
            ("Misheard? Said it another way?", "Dilo forgives near-misses like “no paragraph” or “knew line”. With AI clean-up on, your AI tells an editing command from words you're dictating to someone (“please make it shorter for the client”)."),
        };
        Fill(CommandsPanel, list);
        FillAccounts();
        Fill(AroundPanel,
        [
            ("“Go to Claude, open the QoreBit chat and type hello world”", "Several steps in one go, done in order. If Dilo can't find one of them, it says which, and types nothing."),
            ("“Go to Gmail”, “Claude in Chrome”, “The Claude app”, “My work Gmail”", "Finds it wherever it's open: an app's window or a tab in any browser window, in any of your browser accounts. Say the name again (or “the other Claude”) to switch between two of them. If it isn't open, Dilo opens it, in the account you named."),
            ("“Click Send”, “Double click Budget”, “Right click …”", "Clicks what you name in the window in front. If several things match, Dilo numbers them and you say which."),
            ("Hold the command key: numbers appear", "On anything you can click, in any app and on any website. Say a number with the key still held and Dilo clicks it; say anything else and the numbers go. A busy screen shows a few big numbered areas first: say the area, then hold the key again and say the number."),
            ("“Show numbers”, then “Five”", "Numbers what you can click. A busy screen is shown as a few big numbered areas first: say the area, then the number in it. “Show links”, “show buttons”, “show boxes” or “show tabs” number just those. “Hide numbers” takes them away."),
            ("“Show grid”", "For anything that has no name: say a number to zoom in, then “click”."),
            ("“Go to Chrome”, “Open Calculator”, “Next window”", "Switches to a window, or opens the app. “Open a new Chrome window” or “a new Claude window” starts a fresh one. Also “minimize”, “maximize”, “close this window” and “show desktop”."),
            ("“Move it to the other monitor”, then “Maximize it”", "Sends the window in front to your other screen, in the same place and shape (a full-screen window fills the new screen). With more screens: “the left monitor”, “the right one”, “monitor two”, “the main screen”. Name a window to move that one: “move Chrome to the other monitor”. In one go: “open Notepad, move it to the other monitor and maximize it”."),
            ("“Open alt tab” or “Show windows”, then “Next”, “Back”, “Select”", "Opens the Alt + Tab switcher and leaves it open. Step through your windows with “next” (or “go forward”) and “back” (or “go backward”), also “next three times”, then say “select”. “Cancel” closes it."),
            ("“Go to youtube.com”, “Google blue shoes”", "Opens a website or a search. In a browser, also “new tab”, “next tab”, “close tab”, “go back” and “refresh”."),
            ("“Scroll down”, “Scroll up a little”, “Go to the top”", "Moves the page."),
            ("“Go to the Dilo app chat and type hello”, then “Enter”", "Opens the chat with that name and writes in its message box. “Enter” sends it."),
            ("“Press escape”, “Press down five times”, “Press control S”", "Any key, or keys together. Also “copy that” and “paste that”."),
            ("Said it another way? A name misheard?", "Names in Your words are put right first (“core bit” is QoreBit once it's there). With AI clean-up on, your AI works out what Dilo couldn't place by itself, from the windows that are open and what's on the screen: “bring up my email”, “hit the blue sign-up thing”."),
            ("“Tell Claude to fix the header on the pricing page”", "The same as your send key, said as a command: the message is written in your Claude chat and sent, and you stay where you are. “Ask Claude …” works too."),
            ("“Type hello world”, “…and press enter”", "The only way the command key writes: what comes after “type” goes in the box with the cursor, or in the window's message box."),
            ("Hands-free only: “Start typing”, “Stop typing”, “Go to sleep”, “Wake up”, “Stop listening”", "“Stop listening” closes the microphone. “Hands-free”, said with your command key held, turns it on again."),
        ]);
    }

    /// <summary>
    /// The person's browser accounts (Chrome profiles), with the word each goes by: "my personal Gmail", "Claude in my
    /// work account". Read from the browser's own list on this PC; shown here and nowhere else.
    /// </summary>
    private void FillAccounts()
    {
        var profiles = Platform.BrowserTabs.Profiles();
        BrowserAccountsPanel.Children.Clear();
        // One account needs no telling apart.
        BrowserAccountsPanel.Visibility = profiles.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        if (profiles.Count < 2) return;
        var names = Platform.BrowserTabs.Names(_host.Settings.AccountNames);
        BrowserAccountsPanel.Children.Add(new TextBlock { Text = "Your browser accounts", Style = (Style)FindResource("Strong") });
        BrowserAccountsPanel.Children.Add(new TextBlock
        {
            Style = (Style)FindResource("Small"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 8),
            Text = "Say which one you mean: “my personal Gmail”, “Claude in my work account”, “a new tab in my personal account”. Give each account the word you'd say for it.",
        });
        foreach (var profile in profiles.Take(8))
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
            var browser = profile.Browser switch { "chrome" => "Chrome", "msedge" => "Edge", _ => "Brave" };
            var guessed = names.FirstOrDefault(n => n.Key == profile.Key)?.Says is { Count: > 0 } says ? string.Join(", ", says.Take(3).Select(s => "“" + s + "”")) : "no word yet";
            var about = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            about.Children.Add(new TextBlock { Text = $"{browser} · {profile.Name}", Style = (Style)FindResource("Strong"), TextTrimming = TextTrimming.CharacterEllipsis });
            about.Children.Add(new TextBlock
            {
                Style = (Style)FindResource("Small"), TextTrimming = TextTrimming.CharacterEllipsis,
                Text = (profile.Email.Length > 0 ? profile.Email + " · " : "") + "Dilo knows it as " + guessed,
            });
            var box = new TextBox
            {
                Style = (Style)FindResource("Field"), Height = 38, AcceptsReturn = false, TextWrapping = TextWrapping.NoWrap,
                Text = _host.Settings.AccountNames.GetValueOrDefault(profile.Key) ?? "", ToolTip = "The word you'd say for this account, like “personal” or “work”.",
            };
            var key = profile.Key;
            void Save()
            {
                var word = box.Text.Trim();
                if (word == (_host.Settings.AccountNames.GetValueOrDefault(key) ?? "")) return;
                if (word.Length == 0) _host.Settings.AccountNames.Remove(key); else _host.Settings.AccountNames[key] = word;
                _host.SaveSettings();
                Dispatcher.BeginInvoke(FillAccounts);
            }
            box.LostKeyboardFocus += (_, _) => Save();
            box.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) Save(); };
            Grid.SetColumn(box, 1);
            row.Children.Add(about);
            row.Children.Add(box);
            BrowserAccountsPanel.Children.Add(row);
        }
    }

    /// <summary>What Dilo has noticed about how this person works, in plain words, each with a way to make it forget.</summary>
    private void FillHabits()
    {
        var settings = _host.Settings;
        // Only what it acts on: something seen once isn't a habit yet.
        var habits = settings.Habits.Where(h => h.Times >= Dilo.Core.Text.Habits.Enough).ToList();
        var key = string.Join("|", habits.Select(h => h.Kind + h.Key + h.Value)) + settings.LearnHabits;
        if (key == _habitsShown) return;
        _habitsShown = key;
        HabitsPanel.Children.Clear();
        HabitsPanel.Visibility = habits.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (habits.Count == 0) return;
        HabitsPanel.Children.Add(new TextBlock { Text = "What Dilo has learned about how you work", Style = (Style)FindResource("Small"), Margin = new Thickness(0, 0, 0, 4) });
        foreach (var habit in habits)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
            var forget = new Button { Content = "Forget", Style = (Style)FindResource("LinkButton"), Margin = new Thickness(12, 0, 0, 0) };
            forget.Click += (_, _) =>
            {
                settings.Habits.RemoveAll(h => h.Kind == habit.Kind && h.Key == habit.Key);
                _host.SaveSettings();
                FillHabits();
            };
            DockPanel.SetDock(forget, Dock.Right);
            row.Children.Add(forget);
            // An account is shown by the word the person has for it, not by the browser's folder.
            var shown = habit.Kind == Dilo.Core.Text.Habits.Place && habit.Value.StartsWith("tab:", StringComparison.Ordinal) && habit.Value.Length > 4
                ? habit with { Value = "tab:" + (settings.AccountNames.GetValueOrDefault(habit.Value[4..]) is { Length: > 0 } nick ? nick.Split(',')[0].Trim()
                    : Platform.BrowserTabs.Profiles().FirstOrDefault(p => p.Key == habit.Value[4..])?.Name ?? "other") }
                : habit;
            row.Children.Add(new TextBlock { Text = "• " + Dilo.Core.Text.Habits.Describe(shown), Style = (Style)FindResource("BodyText"), TextWrapping = TextWrapping.Wrap });
            HabitsPanel.Children.Add(row);
        }
    }
    private string? _habitsShown;

    private void Fill(Panel panel, (string Say, string Does)[] list)
    {
        foreach (var (say, does) in list)
        {
            var row = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
            row.Children.Add(new TextBlock { Text = say, Style = (Style)FindResource("Strong"), Foreground = Brush("GoldLight"), TextWrapping = TextWrapping.Wrap });
            row.Children.Add(new TextBlock { Text = does, Style = (Style)FindResource("Small"), TextWrapping = TextWrapping.Wrap });
            panel.Children.Add(row);
        }
    }

    private void BuildPlaces()
    {
        foreach (var (place, label) in new[] { (PillPlace.TopMiddle, "Top middle"), (PillPlace.TopRight, "Top right"), (PillPlace.BottomMiddle, "Bottom middle") })
        {
            var r = new RadioButton
            {
                Style = (Style)FindResource("Choice"), GroupName = "place", Tag = place, Margin = new Thickness(0, 0, 8, 0),
                Content = new TextBlock { Text = label, Style = (Style)FindResource("Strong") },
            };
            r.Checked += (_, _) =>
            {
                if (_loading || _host.Settings.PillPlace == place) return;
                _host.Settings.PillPlace = place;
                _host.SaveSettings();
                _host.Raise();
                _host.Pill.Message("Dilo's pill shows here now", 1.6);
            };
            PlacePanel.Children.Add(r);
        }
    }

    private void BuildLearned()
    {
        LearnedPanel.Children.Clear();
        var learned = _host.Settings.Learned;
        LearnedBox.Visibility = learned.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        foreach (var fix in learned.Take(60))
        {
            var chip = new Border { Style = (Style)FindResource("Badge"), Padding = new Thickness(12, 5, 6, 5), Margin = new Thickness(0, 0, 8, 8) };
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var text = fix.Keep ? $"Keep “{fix.Heard}”" : fix.ByContext ? $"{fix.Heard} → {fix.Use}, where it fits" : $"{fix.Heard} → {fix.Use}";
            row.Children.Add(new TextBlock { Text = text, FontFamily = (FontFamily)FindResource("Sans"), FontSize = 13, Foreground = Brush("Text"), VerticalAlignment = VerticalAlignment.Center });
            var x = new Button { Content = "×", Style = (Style)FindResource("LinkButton"), Margin = new Thickness(8, 0, 2, 0), Padding = new Thickness(2, 0, 2, 0), ToolTip = "Forget this" };
            x.Click += (_, _) =>
            {
                _host.Settings.Learned.Remove(fix);
                _host.SaveSettings();
                _host.Raise();
            };
            row.Children.Add(x);
            chip.Child = row;
            LearnedPanel.Children.Add(chip);
        }
    }

    // ---- Your words ----

    private void BuildWords()
    {
        WordsPanel.Children.Clear();
        foreach (var word in _host.Settings.Words)
        {
            var chip = new Border
            {
                Style = (Style)FindResource("Badge"), Padding = new Thickness(12, 5, 6, 5), Margin = new Thickness(0, 0, 8, 8),
            };
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new TextBlock { Text = word, FontFamily = (FontFamily)FindResource("Sans"), FontSize = 13, Foreground = Brush("Text"), VerticalAlignment = VerticalAlignment.Center });
            var x = new Button { Content = "×", Style = (Style)FindResource("LinkButton"), Margin = new Thickness(8, 0, 2, 0), ToolTip = $"Remove {word}", Padding = new Thickness(2, 0, 2, 0) };
            x.Click += (_, _) =>
            {
                _host.Settings.Words.Remove(word);
                _host.SaveSettings();
                _host.Raise();
            };
            row.Children.Add(x);
            chip.Child = row;
            WordsPanel.Children.Add(chip);
        }
    }

    private void AddWord_Click(object sender, RoutedEventArgs e) => AddWord();

    // ---- Long lists, folded away until asked for ----

    private static void Fold(FrameworkElement panel, Button toggle, string show, string hide)
    {
        var open = panel.Visibility != Visibility.Visible;
        panel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        toggle.Content = open ? hide + "  ▴" : show + "  ▾";
    }

    private void AroundToggle_Click(object sender, RoutedEventArgs e) => Fold(AroundPanel, AroundToggle, "Show everything you can say", "Hide the list");
    private void CommandsToggle_Click(object sender, RoutedEventArgs e) => Fold(CommandsPanel, CommandsToggle, "Show all of them", "Hide the list");

    private void EarlierToggle_Click(object sender, RoutedEventArgs e)
    {
        var all = WhatsNewText.Text.Length < AppInfo.WhatsNew.Trim().Length - 5;
        WhatsNewText.Text = all ? AppInfo.WhatsNew.Trim() : string.Join("\n", AppInfo.Latest);
        EarlierToggle.Content = all ? "Only the latest  ▴" : "Earlier changes  ▾";
    }

    // ---- Get started ----

    /// <summary>
    /// On a new PC: the two things to do, in order, with the download right here instead of nine cards down. It stays
    /// until the first sentence has been typed, says where Dilo lives, and then goes for good.
    /// </summary>
    private void ShowStart()
    {
        var s = _host.Settings;
        var key = s.TalkKeyName;
        // Someone who has dictated before doesn't need telling.
        if (!s.Started && !_previewStart && (_host.History.Items.Count > 0 || _host.History.Archived.Count > 0)) { s.Started = true; _host.SaveSettings(); }
        if (s.Started) { StartCard.Visibility = Visibility.Collapsed; return; }
        StartCard.Visibility = Visibility.Visible;
        var engine = _host.Listener.Engine;
        var download = _host.Downloads.Values.FirstOrDefault();
        var first = Engines.All.FirstOrDefault(e => !e.Hidden);
        var said = _host.Tally.Summary().AllWords > 0;
        Step1Bar.Visibility = Visibility.Collapsed;
        Step1Button.Visibility = Visibility.Collapsed;
        Step1Note.Foreground = Brush("Muted");
        if (engine is not null)
        {
            Step1Mark.Text = "✓";
            Step1Title.Text = "Dilo's voice is ready";
            Step1Note.Text = $"{engine.Name}. It runs on this PC: nothing you say leaves it.";
        }
        else if (_host.Loading is { } loading)
        {
            Step1Mark.Text = "1";
            Step1Title.Text = "Getting Dilo's voice ready…";
            Step1Note.Text = $"{loading.Name} is loading. A few seconds.";
        }
        else if (download is not null)
        {
            var p = download.Progress;
            Step1Mark.Text = "1";
            Step1Title.Text = p.Stage is "Downloading" or "Starting" ? $"Downloading Dilo's voice: {p.Fraction:P0}" : p.Stage + "…";
            Step1Note.Text = p.Stage is "Downloading" or "Starting" ? $"{p.Done / 1e6:N0} of {p.Total / 1e6:N0} MB. You can keep using your PC; this window can stay open or closed."
                : "Almost there.";
            Step1Bar.Visibility = Visibility.Visible;
            Step1Bar.Value = p.Fraction;
        }
        else
        {
            Step1Mark.Text = "1";
            Step1Title.Text = "Get Dilo's voice";
            Step1Note.Text = _host.EngineProblem ?? "The part that turns your speech into words. One download; after that Dilo works without the internet, and nothing you say leaves this PC.";
            if (_host.EngineProblem is not null) Step1Note.Foreground = Brush("Rose");
            if (first is not null)
            {
                Step1Button.Visibility = Visibility.Visible;
                Step1Button.Content = _host.EngineProblem is null ? $"Download · {first.ArchiveBytes / 1e6:N0} MB" : "Try again";
                Step1Button.Tag = first;
            }
        }
        Step2Mark.Text = said ? "✓" : "2";
        Step2Mark.Opacity = Step2Title.Opacity = Step2Note.Opacity = engine is null ? 0.45 : 1;
        Step2Title.Text = said ? "You're set" : "Say something";
        Step2Note.Text = said
            ? $"That's all there is to it: hold {key} anywhere you can type. Dilo lives by the clock in the taskbar (behind the ^ arrow on Windows 11), and closing this window doesn't stop it. "
              + $"Next, hold {s.CommandShortcut.Name} and ask “what can I say?”"
            : $"Click in the box below, hold {key}, say a sentence, and let go. Your words are typed where the cursor is, here or in any app.";
        StartTitle.Text = said ? "You're set" : "Get started";
        StartDone.Visibility = said ? Visibility.Visible : Visibility.Collapsed;
    }

    private void StartDownload_Click(object sender, RoutedEventArgs e)
    {
        if (Step1Button.Tag is EngineInfo engine) _ = _host.DownloadAsync(engine);
    }

    private void StartDone_Click(object sender, RoutedEventArgs e)
    {
        _host.Settings.Started = true;
        _host.SaveSettings();
        ShowStart();
    }

    /// <summary>The key was pressed with no voice yet: the first step is brought into view.</summary>
    public void ShowFirstStep() => Scroller.ScrollToTop();

    // ---- Your week ----

    /// <summary>What Dilo did for the person this week, in four numbers. Hidden until there's something to show.</summary>
    private void FillWeek()
    {
        var s = _host.Tally.Summary();
        WeekCard.Visibility = s.Any ? Visibility.Visible : Visibility.Collapsed;
        if (!s.Any) return;
        var cells = new (string Name, string Value, string Under)[]
        {
            ("Words by voice", s.WeekWords.ToString("N0"), "in the last 7 days"),
            ("Time saved", Dilo.Core.Storage.Tally.Minutes(s.WeekMinutesSaved), "against typing them"),
            ("Commands done", s.WeekCommands.ToString("N0"), "without the mouse"),
            ("Days in a row", s.Streak.ToString("N0"), s.Streak >= 2 ? "keep it going" : "with Dilo"),
        };
        var key = string.Join("|", cells.Select(c => c.Value)) + s.AllWords;
        if (key == _weekShown) return;
        _weekShown = key;
        WeekGrid.Children.Clear();
        for (var i = 0; i < cells.Length; i++)
        {
            var cell = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
            cell.Children.Add(new TextBlock { Text = cells[i].Name.ToUpperInvariant(), Style = (Style)FindResource("Eyebrow") });
            cell.Children.Add(new TextBlock { Text = cells[i].Value, Style = (Style)FindResource("H2"), Foreground = Brush("GoldLight"), Margin = new Thickness(0, 2, 0, 0) });
            cell.Children.Add(new TextBlock { Text = cells[i].Under, Style = (Style)FindResource("Small") });
            Grid.SetColumn(cell, i);
            WeekGrid.Children.Add(cell);
        }
        WeekNote.Text = (s.AllWords > s.WeekWords ? $"Since you started: {s.AllWords:N0} words, {Dilo.Core.Storage.Tally.Minutes(s.AllMinutesSaved)} saved. " : "")
            + (s.WordsAMinute >= 60 ? $"You talk at about {s.WordsAMinute} words a minute; typing manages about 40. " : "")
            + "Counted on this PC, in numbers only.";
    }
    private string? _weekShown;

    // ---- Saved phrases ----

    private void FillSnippets()
    {
        var settings = _host.Settings;
        var key = string.Join("|", settings.Snippets.Select(s => s.Cue + "=" + s.Text)) + settings.TalkKeyName;
        if (key == _snippetsShown) return;
        _snippetsShown = key;
        SnippetsLead.Text = $"Things you write again and again: an address, a link, a sign-off, a standard reply. Hold {settings.TalkKeyName}, say only its words, and Dilo types the whole thing exactly as saved.";
        SnippetsPanel.Children.Clear();
        foreach (var snippet in settings.Snippets)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var remove = new Button { Content = "Remove", Style = (Style)FindResource("LinkButton"), Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top };
            remove.Click += (_, _) =>
            {
                settings.Snippets.RemoveAll(s => s.Cue == snippet.Cue);
                _host.SaveSettings();
                FillSnippets();
            };
            DockPanel.SetDock(remove, Dock.Right);
            row.Children.Add(remove);
            var text = new TextBlock { Style = (Style)FindResource("BodyText"), TextWrapping = TextWrapping.Wrap };
            text.Inlines.Add(new System.Windows.Documents.Run("“" + snippet.Cue + "”") { FontWeight = FontWeights.SemiBold, Foreground = Brush("Text") });
            var shown = snippet.Text.ReplaceLineEndings(" ⏎ ");
            text.Inlines.Add(new System.Windows.Documents.Run("  →  " + (shown.Length > 110 ? shown[..108] + "…" : shown)));
            row.Children.Add(text);
            SnippetsPanel.Children.Add(row);
        }
    }
    private string? _snippetsShown;

    private void AddSnippet_Click(object sender, RoutedEventArgs e)
    {
        var settings = _host.Settings;
        var cue = SnippetCueBox.Text.Trim();
        var text = SnippetTextBox.Text.Trim('\r', '\n');
        var problem = settings.Snippets.Count >= 100 ? "That's a lot of phrases. Remove one first." : Dilo.Core.Text.Snippets.Problem(cue, text, settings.Snippets);
        SnippetProblem.Text = problem ?? "";
        SnippetProblem.Visibility = problem is null ? Visibility.Collapsed : Visibility.Visible;
        if (problem is not null) return;
        settings.Snippets.Add(new Dilo.Core.Text.Snippet(cue, text.Length > 4000 ? text[..4000] : text));
        _host.SaveSettings();
        SnippetCueBox.Text = "";
        SnippetTextBox.Text = "";
        FillSnippets();
    }

    private void AddWord()
    {
        foreach (var raw in WordBox.Text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var word = raw.Length > 60 ? raw[..60] : raw;
            if (!_host.Settings.Words.Contains(word, StringComparer.OrdinalIgnoreCase)) _host.Settings.Words.Add(word);
        }
        WordBox.Text = "";
        _host.SaveSettings();
        _host.Raise();
    }

    // ---- AI clean-up ----

    private void BuildAiChoices()
    {
        var choices = new (AiChoice Ai, string Title, string Note)[]
        {
            (AiChoice.Claude, "Claude", "Recommended. Quickest: Dilo keeps Claude ready in the background, so a dictation takes about a second more. Uses your Claude sign-in through Claude Code."),
            (AiChoice.ChatGpt, "ChatGPT", "Uses your ChatGPT sign-in through Codex. A few seconds slower per dictation."),
            (AiChoice.Off, "Off", "Only the voice engine and your words, all on this PC."),
        };
        foreach (var (ai, title, note) in choices)
        {
            var content = new StackPanel();
            content.Children.Add(new TextBlock { Text = title, Style = (Style)FindResource("Strong") });
            content.Children.Add(new TextBlock { Text = note, Style = (Style)FindResource("Small"), TextWrapping = TextWrapping.Wrap });
            var r = new RadioButton { Style = (Style)FindResource("Choice"), Content = content, Tag = ai, GroupName = "ai" };
            r.Checked += (_, _) => { if (!_loading && _host.Settings.Ai != ai) { AiTestResult.Visibility = Visibility.Collapsed; _host.SetAi(ai); } };
            AiChoices.Children.Add(r);
        }
    }

    private void ShowAi()
    {
        var s = _host.Settings;
        var link = _host.AiLink;
        foreach (RadioButton r in AiChoices.Children) r.IsChecked = (AiChoice)r.Tag == s.Ai;
        AiContextBox.IsChecked = s.AiSeesContext;
        AiContextBox.Visibility = s.Ai == AiChoice.Off ? Visibility.Collapsed : Visibility.Visible;
        var name = AiConnection.AiName(s.Ai);
        var app = AiConnection.AppName(s.Ai);
        (string Title, string Note, string? Button, string Badge) view = link.State switch
        {
            AiState.Off => ("", "", null, "Off"),
            AiState.Checking => ($"Looking for {app}…", "", null, "Checking"),
            AiState.NotInstalled => s.Ai == AiChoice.ChatGpt
                ? ("Codex isn't on this PC yet", "Codex is OpenAI's app that lets Dilo use your own ChatGPT plan. Install it, then come back here.", "Get Codex", "Not set up")
                : ("Claude Code isn't on this PC yet", "Claude Code is Anthropic's app that lets Dilo use your own Claude plan. Dilo installs it for you in about a minute.", "Install Claude Code", "Not set up"),
            AiState.Installing => ("Installing Claude Code…", "This takes about a minute. You can keep using Dilo.", null, "Installing"),
            AiState.SignedOut => ($"Sign in to {name}", $"{app} is installed. Sign in with your {name} account; your browser opens to do it.", "Sign in", "Not signed in"),
            AiState.SigningIn => ($"Waiting for you to sign in to {name}…", "Finish signing in, in your browser. Dilo notices by itself.", "Open sign-in again", "Signing in"),
            _ => ($"{name}{(link.ModelName is { } using_ ? " " + using_ : "")} is cleaning up your dictations", link.Problem ?? $"Through {app}, with your own sign-in. If it takes more than a few seconds, Dilo types the words as it heard them.", "Try it", "On"),
        };
        AiStatusBox.Visibility = s.Ai == AiChoice.Off ? Visibility.Collapsed : Visibility.Visible;
        AiStatusTitle.Text = view.Title;
        AiStatusNote.Text = link.State == AiState.Ready || link.Problem is null ? view.Note : $"{view.Note} {link.Problem}";
        AiStatusNote.Foreground = Brush(link.Problem is not null ? "Rose" : "Muted");
        AiStatusNote.Visibility = string.IsNullOrEmpty(AiStatusNote.Text) ? Visibility.Collapsed : Visibility.Visible;
        AiAction.Visibility = view.Button is null ? Visibility.Collapsed : Visibility.Visible;
        AiAction.Content = view.Button ?? "";
        AiAction.Style = (Style)FindResource(link.State == AiState.Ready || link.State == AiState.SigningIn ? "GhostButton" : "GoldButton");
        AiBadgeText.Text = view.Badge;
        ShowModel();
        BuildAccounts();
    }

    /// <summary>Which model does the work, and (for Claude) a choice of others.</summary>
    private void ShowModel()
    {
        var s = _host.Settings;
        ModelBox.Visibility = s.Ai == AiChoice.Off ? Visibility.Collapsed : Visibility.Visible;
        ModelPanel.Visibility = s.Ai == AiChoice.Claude ? Visibility.Visible : Visibility.Collapsed;
        var model = AiModels.Find(s.ClaudeModel);
        ModelHint.Text = s.Ai == AiChoice.ChatGpt
            ? $"ChatGPT uses the model Codex is set to{(_host.AiLink.ModelName is { } m ? ": " + m : "")}. Change it in Codex."
            : $"{model.Name}: {model.Note}";
        foreach (RadioButton r in ModelPanel.Children) r.IsChecked = (string)r.Tag == model.Id;
    }

    private void BuildModels()
    {
        foreach (var model in AiModels.Claude)
        {
            var r = new RadioButton
            {
                Style = (Style)FindResource("Choice"), GroupName = "model", Tag = model.Id, Margin = new Thickness(0, 0, 8, 0),
                Content = new TextBlock { Text = model.Name, Style = (Style)FindResource("Strong") },
            };
            r.Checked += (_, _) => { if (!_loading && _host.Settings.ClaudeModel != model.Id) _host.AiLink.SelectModel(model.Id); };
            ModelPanel.Children.Add(r);
        }
    }

    /// <summary>The accounts to choose from: the one this PC's Claude Code (or Codex) is signed in to, and any added here.</summary>
    private void BuildAccounts()
    {
        var s = _host.Settings;
        var link = _host.AiLink;
        var show = s.Ai != AiChoice.Off && link.State is not (AiState.NotInstalled or AiState.Installing or AiState.Checking) && link.Exe is not null;
        AccountsBox.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        AccountsPanel.Children.Clear();
        if (!show) return;
        var name = AiConnection.AiName(s.Ai);
        var app = AiConnection.AppName(s.Ai);
        AccountsHint.Text = $"Dilo uses the {name} account that {app} is signed in to on this PC (it's separate from the {name} app's own sign-in). To use a different one, such as work instead of personal, add it here and pick it.";
        AddAccount.Content = $"+ Add another {name} account";
        var current = link.Account.Id;
        foreach (var (account, email) in link.Accounts)
        {
            var selected = account.Id == current;
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var text = new StackPanel();
            var title = email ?? (account.IsThisPcs ? $"{app}'s own sign-in" : "Not signed in yet");
            text.Children.Add(new TextBlock { Text = title, Style = (Style)FindResource("Strong") });
            var note = account.IsThisPcs ? $"The account {app} uses on this PC" : "Added in Dilo";
            if (selected && link.State == AiState.SignedOut) note += " · not signed in";
            if (selected && link.State == AiState.Ready) note += " · in use";
            text.Children.Add(new TextBlock { Text = note, Style = (Style)FindResource("Small") });
            grid.Children.Add(text);
            if (!account.IsThisPcs)
            {
                var remove = new Button { Content = "Remove", Style = (Style)FindResource("LinkButton"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
                var id = account.Id!;
                remove.Click += async (_, e) =>
                {
                    e.Handled = true;
                    if (Sure($"Sign out of {title} and remove it from Dilo?")) await link.RemoveAccountAsync(id);
                };
                Grid.SetColumn(remove, 1);
                grid.Children.Add(remove);
            }
            var r = new RadioButton { Style = (Style)FindResource("Choice"), Content = grid, GroupName = "account", IsChecked = selected, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            var pick = account.Id;
            r.Checked += async (_, _) => { if (!_loading && link.Account.Id != pick) await link.SelectAccountAsync(pick); };
            AccountsPanel.Children.Add(r);
        }
    }

    private async void AddAccount_Click(object sender, RoutedEventArgs e) => await _host.AiLink.AddAccountAsync();

    private async void AiAction_Click(object sender, RoutedEventArgs e)
    {
        var link = _host.AiLink;
        switch (link.State)
        {
            case AiState.NotInstalled when _host.Settings.Ai == AiChoice.ChatGpt:
                if (!Unelevated.Start("https://github.com/openai/codex")) Process.Start(new ProcessStartInfo("https://github.com/openai/codex") { UseShellExecute = true });
                break;
            case AiState.NotInstalled:
                await link.InstallClaudeAsync();
                break;
            case AiState.SignedOut:
            case AiState.SigningIn:
                await link.SignInAsync();
                break;
            case AiState.Ready:
                AiAction.IsEnabled = false;
                AiTestResult.Visibility = Visibility.Visible;
                AiTestResult.Text = $"Asking {link.Fixer?.Name}…";
                try { AiTestResult.Text = await link.TestAsync(); }
                catch (Exception ex) { AiTestResult.Text = ex.Message; Log.Write("ai", ex); }
                finally { AiAction.IsEnabled = true; }
                break;
        }
    }

    private async void Compare_Click(object sender, RoutedEventArgs e)
    {
        var engines = _host.Store.Installed.Where(x => !x.Hidden).ToList();
        if (engines.Count == 0 || _comparing) return;
        _comparing = true;
        CompareButton.IsEnabled = false;
        CompareResults.Children.Clear();
        var buffer = new List<float>();
        var mic = new Microphone(_host.Settings.Microphone);
        mic.Samples += s => { lock (buffer) buffer.AddRange(s); };
        mic.Level += l => Dispatcher.BeginInvoke(() => CompareLevel.Value = l);
        try
        {
            mic.Start();
            CompareLevel.Visibility = Visibility.Visible;
            for (var i = 8; i > 0; i--)
            {
                CompareHint.Text = $"Talk now… {i}";
                await Task.Delay(1000);
            }
            mic.Stop();
            CompareLevel.Visibility = Visibility.Collapsed;
            float[] samples;
            lock (buffer) samples = buffer.ToArray();

            foreach (var engine in engines)
            {
                CompareHint.Text = $"Writing it with {engine.Name}…";
                var heard = await Task.Run(() =>
                {
                    if (_host.Listener.Engine?.Id == engine.Id) return _host.Listener.Hear(samples);
                    using var other = Transcriber.Load(engine, _host.Store.FolderOf(engine));
                    return _host.Listener.Hear(samples, other);
                });
                CompareResults.Children.Add(CompareRow(engine, heard));
            }
            CompareHint.Text = "Pick the one that wrote it best, with “Use this” above.";
        }
        catch (MicrophoneException ex) { CompareHint.Text = ex.Message; }
        catch (Exception ex)
        {
            Log.Write("compare", ex);
            CompareHint.Text = "The comparison stopped: " + ex.Message;
        }
        finally
        {
            mic.Dispose();
            CompareLevel.Visibility = Visibility.Collapsed;
            _comparing = false;
            CompareButton.IsEnabled = true;
        }
    }

    private FrameworkElement CompareRow(EngineInfo engine, Heard heard)
    {
        var s = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        var took = heard.Transcription is { } t ? $" · written in {t.Took.TotalSeconds:0.0} s" : "";
        s.Children.Add(new TextBlock { Text = engine.Name + took, Style = (Style)FindResource("Eyebrow"), FontSize = 11.5 });
        s.Children.Add(new TextBlock
        {
            Text = heard.NobodySpoke ? "(heard nothing)" : heard.Text, Style = (Style)FindResource("Strong"), Margin = new Thickness(0, 3, 0, 0),
        });
        return s;
    }

    /// <summary>The bar at the top: which Dilo this is, and the one button that takes an update from check to restart.</summary>
    private void ShowUpdate()
    {
        if (_updating) return;
        var u = _host.Update;
        UpdateStatus.Text = u is null ? $"Dilo by Noctera · {AppInfo.VersionText}" : $"Dilo {u.Version} is available";
        UpdateButton.Content = u is null ? "Check for updates" : _host.ReadyInstaller is null ? $"Update to {u.Version}" : "Restart to update";
        UpdateButton.Style = (Style)FindResource(u is null ? "GhostButton" : "GoldButton");
        UpdateButton.IsEnabled = true;
        UpdateProgress.Visibility = Visibility.Collapsed;
        if (_host.ReadyInstaller is null) RestartPrompt.Visibility = Visibility.Collapsed;
    }

    private void Update_Click(object sender, RoutedEventArgs e) => _ = UpdateAsync();

    /// <summary>Looks for a newer Dilo, downloads it, then asks to restart. Also the tray's "Check for updates".</summary>
    internal async Task UpdateAsync()
    {
        if (_updating) return;
        if (_host.ReadyInstaller is not null) { AskToRestart(); return; }
        _updating = true;
        string? say = null;
        try
        {
            UpdateButton.IsEnabled = false;
            UpdateButton.Content = "Checking…";
            var reached = await _host.CheckForUpdateAsync(TimeSpan.Zero, notify: false);
            if (_host.Update is not { } update)
            {
                say = reached ? $"You have the newest Dilo · {AppInfo.VersionText}" : "Couldn't check for updates. Check your internet and try again.";
                return;
            }
            UpdateStatus.Text = $"Downloading Dilo {update.Version}";
            UpdateButton.Content = "Downloading…";
            UpdateProgress.Value = 0;
            UpdateProgress.Visibility = Visibility.Visible;
            var file = await Updater.DownloadAsync(update, new Progress<double>(p => UpdateProgress.Value = p));
            _host.SetReadyInstaller(update, file);
        }
        catch (Exception ex)
        {
            Log.Write("update", ex);
            say = "The update didn't download: " + ex.Message;
        }
        finally
        {
            _updating = false;
            ShowUpdate();
            if (say is not null) UpdateStatus.Text = say;
        }
        if (_host.ReadyInstaller is not null) AskToRestart();
    }

    private async Task WatchInstallerAsync(System.Diagnostics.Process? installer)
    {
        try
        {
            if (installer is not null) await installer.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(3));
            else await Task.Delay(TimeSpan.FromSeconds(60));
            await Task.Delay(2000);
        }
        catch (Exception e) when (e is TimeoutException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
        // Dilo is still running: the update didn't happen.
        _updating = false;
        _host.ForgetInstaller();
        ShowUpdate();
        UpdateStatus.Text = "The update didn't finish (something stopped the installer). Press the button to try again.";
    }

    private void AskToRestart()
    {
        RestartTitle.Text = $"Dilo {_host.Update?.Version} is ready. Restart Dilo now?";
        RestartNews.Text = _host.Update?.Notes.Trim() ?? "";
        RestartNews.Visibility = RestartNews.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        RestartPrompt.Visibility = Visibility.Visible;
    }

    private void Restart_Click(object sender, RoutedEventArgs e)
    {
        if (_host.ReadyInstaller is not { } file) return;
        if (_host.Downloads.Count > 0)
        {
            // Restarting now would throw away a voice download that's under way.
            UpdateStatus.Text = "A voice is still downloading. Restart when it's done, so it isn't lost.";
            return;
        }
        try
        {
            var installer = Updater.RunInstaller(file);
            _updating = true;
            UpdateStatus.Text = "Restarting Dilo…";
            UpdateButton.IsEnabled = false;
            RestartPrompt.Visibility = Visibility.Collapsed;
            // The installer closes Dilo within moments. Still here after it ended (blocked by an antivirus, say)? Then say so.
            _ = WatchInstallerAsync(installer);
        }
        catch (Exception ex)
        {
            // Say, Windows cleared the temp folder: fetch it again next time.
            Log.Write("update", ex);
            _host.ForgetInstaller();
            ShowUpdate();
            UpdateStatus.Text = "The update didn't start. Press the button to try again.";
        }
    }

    private void Later_Click(object sender, RoutedEventArgs e) => RestartPrompt.Visibility = Visibility.Collapsed;

    private void Site_Click(object sender, RoutedEventArgs e)
    {
        try { if (!Unelevated.Start("https://noctera.net/")) Process.Start(new ProcessStartInfo("https://noctera.net/") { UseShellExecute = true }); }
        catch (Exception x) when (x is System.ComponentModel.Win32Exception or InvalidOperationException) { Log.Write("site", x); }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    /// <summary>A dark title bar, to match the page (Windows 10 20H1 and later).</summary>
    private void DarkTitleBar()
    {
        var on = 1;
        _ = DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 20, ref on, sizeof(int));
    }

    /// <summary>For screenshots: opens the newest dictation and the archive.</summary>
    internal void OpenFirstDictation()
    {
        if (_host.History.Items.FirstOrDefault() is { } d) _openItems.Add(d.Key);
        _host.Settings.TranscriptOpen = true;
        _archiveOpen = true;
        BuildHistory();
    }

    /// <summary>For screenshots: the whole page, however long.</summary>
    internal FrameworkElement PageElement => Page;
    internal FrameworkElement StartElement => StartCard;
    private bool _previewStart;
    /// <summary>For CI pictures: the Get started card as a new person sees it, whatever this PC has done before.</summary>
    internal void PreviewStart(bool on)
    {
        _previewStart = on;
        _host.Settings.Started = !on;
        ShowStart();
    }
    internal FrameworkElement RootElement => Root;
    internal TextBox TryField => TryBox;
}
