using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Dilo.App.Dictation;
using Dilo.App.Platform;
using Dilo.Core.Speech;
using Dilo.Core.Storage;

namespace Dilo.App.Views;

/// <summary>Dilo's one window: try it, pick and download the voice engine, the talk key, the microphone, recent dictations and options.</summary>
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

        Bind(KeepHistory, () => _host.Settings.KeepHistory, v => _host.Settings.KeepHistory = v);
        Bind(SpaceAfter, () => _host.Settings.SpaceAfter, v => _host.Settings.SpaceAfter = v);
        Bind(RestoreClipboard, () => _host.Settings.RestoreClipboard, v => _host.Settings.RestoreClipboard = v);
        Bind(PlaySounds, () => _host.Settings.Sounds, v => _host.Settings.Sounds = v);
        Bind(PausedBox, () => _host.Settings.Paused, v => _host.SetPaused(v));
        Bind(StartWithWindowsBox, () => SafeStartWithWindows(), v =>
        {
            try { StartWithWindows.Set(v); } catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException) { Log.Write("startup", e); }
        });

        VersionText.Text = $"Dilo by Noctera · {AppInfo.VersionText}";
        WhatsNewText.Text = AppInfo.WhatsNew;
        _host.Changed += Refresh;
        Closed += (_, _) =>
        {
            _host.Changed -= Refresh;
            if (_host.Hook.IsRecording) _host.Hook.StopRecording();
        };
        BuildKeys();
        BuildMics();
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
            Lead.Text = $"Hold {key}, talk, and let go. Your words are typed wherever you're writing: email, chat, documents, anywhere.";
            TryHint.Text = $"Click in the box, hold {key} and say a sentence. Let go, and it's typed.";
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

            if (!_updating)
            {
                UpdateCard.Visibility = _host.Update is null ? Visibility.Collapsed : Visibility.Visible;
                if (_host.Update is { } u)
                {
                    UpdateTitle.Text = $"Dilo {u.Version} is ready";
                    UpdateNotes.Text = string.IsNullOrWhiteSpace(u.Notes) ? "It installs in a few seconds and Dilo opens again by itself." : u.Notes.Trim();
                }
            }

            BuildEngines();
            BuildHistory();
            var installed = _host.Store.Installed.Count(x => !x.Hidden);
            if (!_comparing)
            {
                CompareHint.Text = installed >= 2
                    ? "Say a few sentences; each engine writes what it heard, and how long it took."
                    : "Download both engines to compare them. One works too: see what it hears and how fast.";
                CompareButton.IsEnabled = installed >= 1;
            }
            foreach (RadioButton r in KeysPanel.Children) r.IsChecked = (TalkKey)r.Tag == s.TalkKey;
            if (!_host.Hook.IsRecording) ShowOwnShortcut();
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
        _ownNote.Text = "Press your keys together now, then let go. (Esc to stop.)";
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
            ShowOwnShortcut($"Saved. Hold {shortcut.Name} to talk.");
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
            r.Checked += (_, _) => { if (_loading) return; _host.Settings.Microphone = name; _host.SaveSettings(); };
            MicsPanel.Children.Add(r);
        }
        if (devices.Count == 0)
            MicsPanel.Children.Add(new TextBlock { Text = "Windows doesn't see a microphone right now.", Style = (Style)FindResource("Small"), Margin = new Thickness(0, 4, 0, 0) });
    }

    private void BuildHistory()
    {
        HistoryPanel.Children.Clear();
        var items = _host.History.Items.Take(8).ToList();
        HistoryEmpty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ClearHistory.Visibility = items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        foreach (var d in items)
        {
            var g = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var text = new StackPanel();
            var when = d.At.Date == DateTimeOffset.Now.Date ? d.At.ToString("h:mm tt") : d.At.ToString("d MMM, h:mm tt");
            var where = string.IsNullOrEmpty(d.App) ? "" : $" · {d.App}";
            text.Children.Add(new TextBlock { Text = $"{when}{where} · {d.AudioSeconds:0.#} s of talk, written in {d.TookSeconds:0.0} s", Style = (Style)FindResource("Small") });
            text.Children.Add(new TextBlock { Text = d.Text, Style = (Style)FindResource("Strong"), MaxHeight = 62, TextTrimming = TextTrimming.WordEllipsis });
            g.Children.Add(text);
            var copy = new Button { Content = "Copy", Style = (Style)FindResource("LinkButton"), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(16, 2, 0, 0) };
            copy.Click += (_, _) => { try { Clipboard.SetText(d.Text); copy.Content = "Copied"; } catch (COMException) { } };
            Grid.SetColumn(copy, 1);
            g.Children.Add(copy);
            HistoryPanel.Children.Add(g);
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

    private void ClearHistory_Click(object sender, RoutedEventArgs e) => _host.History.Clear();

    private async void Update_Click(object sender, RoutedEventArgs e)
    {
        if (_host.Update is not { } update || _updating) return;
        _updating = true;
        UpdateButton.IsEnabled = false;
        UpdateProgress.Visibility = Visibility.Visible;
        try
        {
            var file = await Updater.DownloadAsync(update, new Progress<double>(p => UpdateProgress.Value = p));
            UpdateNotes.Text = "Installing. Dilo opens again by itself.";
            Updater.RunInstaller(file);
        }
        catch (Exception ex)
        {
            Log.Write("update", ex);
            UpdateNotes.Text = "The update didn't download: " + ex.Message;
            UpdateButton.IsEnabled = true;
            UpdateProgress.Visibility = Visibility.Collapsed;
            _updating = false;
        }
    }

    private async void CheckUpdates_Click(object sender, RoutedEventArgs e)
    {
        CheckUpdates.Content = "Checking…";
        await _host.CheckForUpdateAsync(TimeSpan.Zero);
        CheckUpdates.Content = _host.Update is null ? "Dilo is up to date" : "Check for updates";
    }

    private void Site_Click(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo("https://noctera.net/") { UseShellExecute = true });

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    /// <summary>A dark title bar, to match the page (Windows 10 20H1 and later).</summary>
    private void DarkTitleBar()
    {
        var on = 1;
        _ = DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 20, ref on, sizeof(int));
    }

    /// <summary>For screenshots: the whole page, however long.</summary>
    internal FrameworkElement PageElement => Page;
    internal TextBox TryField => TryBox;
}
