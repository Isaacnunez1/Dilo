using System.Windows;
using Dilo.App.Platform;
using Dilo.App.Views;
using Dilo.Core.Speech;
using Dilo.Core.Storage;
using Dilo.Core.Updates;

namespace Dilo.App.Dictation;

/// <summary>An engine being downloaded: how far along, and how to stop it.</summary>
internal sealed record Download(EngineInfo Engine, EngineProgress Progress, CancellationTokenSource Cancel);

/// <summary>
/// Everything a running Dilo holds: this person's settings and history, the speech engines, the talk key,
/// the pill, the tray icon and the settings window. Windows the UI reads from it and listens to <see cref="Changed"/>.
/// </summary>
internal sealed class DiloHost : IDisposable
{
    public static DiloHost Current { get; private set; } = null!;

    public DiloSettings Settings { get; }
    public History History { get; }
    /// <summary>The tokens Dilo's AI calls used, a day at a time.</summary>
    public UsageLog Usage { get; }
    /// <summary>How much Dilo was used, in numbers only: what "Your week" shows.</summary>
    public Tally Tally { get; }
    public EngineStore Store { get; }
    public Listener Listener { get; }
    public TalkKeyHook Hook { get; }
    public Pill Pill { get; }
    public DictationController Dictation { get; }
    /// <summary>Clicks, scrolls and switches windows by voice.</summary>
    public Navigator Navigator { get; }
    public HandsFree HandsFree { get; }
    public Tray? Tray { get; private set; }
    public AiConnection AiLink { get; }
    /// <summary>The AI dictations go through right now, or null.</summary>
    public Dilo.Core.Ai.IAiFixer? Ai => Settings.Ai == Dilo.Core.Ai.AiChoice.Off ? null : AiLink.Fixer;

    /// <summary>The engine being loaded into memory, if any.</summary>
    public EngineInfo? Loading { get; private set; }
    public string? EngineProblem { get; private set; }
    public Dictionary<string, Download> Downloads { get; } = [];
    public AvailableUpdate? Update { get; private set; }
    /// <summary>The downloaded and checked installer for <see cref="Update"/>, waiting for a restart.</summary>
    public string? ReadyInstaller { get; private set; }

    public void SetReadyInstaller(AvailableUpdate update, string file)
    {
        Update = update;
        ReadyInstaller = file;
    }

    public void ForgetInstaller() => ReadyInstaller = null;

    /// <summary>Something the settings window shows has changed.</summary>
    public event Action? Changed;

    private SettingsWindow? _window;
    private readonly System.Windows.Threading.DispatcherTimer _renewHook = new() { Interval = TimeSpan.FromMinutes(10) };
    private readonly System.Windows.Threading.DispatcherTimer _updateTimer = new() { Interval = TimeSpan.FromHours(6) };

    public DiloHost(string? engineRoot = null, Func<DiloSettings, ISoundSource>? sound = null, bool tray = true)
    {
        Current = this;
        Settings = DiloSettings.Load();
        History = new History();
        Usage = new UsageLog();
        Tally = new Tally();
        Store = new EngineStore(engineRoot);
        Listener = new Listener(AppInfo.SileroPath);
        Hook = new TalkKeyHook(Settings.Shortcut, Settings.CommandShortcut, Settings.SendKey ? Settings.SendShortcut : null) { Enabled = !Settings.Paused };
        Pill = new Pill { Place = Settings.PillPlace };
        sound ??= s => new Microphone(s.Microphone);
        Navigator = new Navigator(this);
        Dictation = new DictationController(this, sound);
        HandsFree = new HandsFree(this, sound);
        AiLink = new AiConnection(this);
        History.Changed += () => Application.Current.Dispatcher.BeginInvoke(Raise);
        Usage.Changed += () => Application.Current.Dispatcher.BeginInvoke(Raise);
        Tally.Changed += () => Application.Current.Dispatcher.BeginInvoke(Raise);
        Hook.Down += _ => CloseHelp();
        if (tray) Tray = new Tray(this);

        // Windows quietly drops a keyboard hook it once found slow; renewing it now and then keeps Dilo answering.
        _renewHook.Tick += (_, _) => { if (Dictation.Idle) Hook.Install(); };
        _renewHook.Start();
        // After the PC was locked (Win + L), slept, or was taken over by remote desktop, Windows can leave Dilo thinking a
        // key is still down: the first press of a shortcut then did nothing. The keys are looked at afresh.
        Microsoft.Win32.SystemEvents.SessionSwitch += OnSessionSwitch;
        Microsoft.Win32.SystemEvents.PowerModeChanged += OnPower;
        Task.Run(() => Updater.CleanUp(ReadyInstaller));
    }

    private void OnSessionSwitch(object? sender, Microsoft.Win32.SessionSwitchEventArgs e)
    {
        if (e.Reason is Microsoft.Win32.SessionSwitchReason.SessionUnlock or Microsoft.Win32.SessionSwitchReason.ConsoleConnect
            or Microsoft.Win32.SessionSwitchReason.RemoteConnect or Microsoft.Win32.SessionSwitchReason.SessionLogon) RenewKeys();
    }

    private void OnPower(object? sender, Microsoft.Win32.PowerModeChangedEventArgs e)
    {
        if (e.Mode == Microsoft.Win32.PowerModes.Resume) RenewKeys();
    }

    private void RenewKeys() => Application.Current?.Dispatcher.BeginInvoke(() =>
    {
        try { if (Dictation.Idle) Hook.Install(); }
        catch (Exception e) { Log.Write("hook", e); }
    });

    public void Raise()
    {
        Pill.Place = Settings.PillPlace;
        Changed?.Invoke();
        Tray?.Refresh();
    }

    /// <summary>Loads the chosen engine (or the first one downloaded) in the background.</summary>
    public void Start(bool background)
    {
        var engine = Engines.Find(Settings.EngineId) is { } chosen && Store.IsInstalled(chosen) ? chosen : Store.Installed.FirstOrDefault(e => !e.Hidden);
        if (engine is not null) _ = LoadAsync(engine);
        var fresh = !Settings.Welcomed;
        if (!background || engine is null || fresh) ShowSettings();
        ShowWhatsNew(fresh);
        _ = AiLink.RefreshAsync();
        _ = CheckForUpdateAsync(TimeSpan.FromSeconds(20));
        _updateTimer.Tick += (_, _) => _ = CheckForUpdateAsync(TimeSpan.Zero);
        _updateTimer.Start();
    }

    private Views.HelpWindow? _help;

    /// <summary>"What can I say?": a short list that fits the window in front. Pressing one of Dilo's keys closes it.</summary>
    public void ShowHelp() => _ = ShowHelpAsync();

    private async Task ShowHelpAsync()
    {
        try
        {
            var front = Native.GetForegroundWindow();
            var window = Desk.Windows().FirstOrDefault(w => w.Handle == front);
            // Asked of the app in front, off Dilo's own thread (which also answers the keyboard), and not waited for long.
            var canWrite = false;
            try { var asked = Task.Run(ContextReader.CanWriteHere); canWrite = await Task.WhenAny(asked, Task.Delay(500)) == asked && await asked; }
            catch (Exception e) when (e is not OutOfMemoryException) { }
            var lines = Dilo.Core.Text.HelpCard.For(window is not null && Desk.IsBrowser(window), canWrite,
                System.Windows.Forms.Screen.AllScreens.Length, Settings.SendKey ? Settings.SendTo : null, Settings.LearnHabits ? Settings.Habits.ToList() : null);
            Application.Current.Dispatcher.Invoke(() =>
            {
                CloseHelp();
                _help = new Views.HelpWindow(lines, Settings.CommandShortcut.Name, Settings.TalkKeyName, ShowSettings);
                _help.Closed += (s, _) => { if (ReferenceEquals(_help, s)) _help = null; };
                _help.Show();
            });
        }
        catch (Exception e) { Log.Write("help", e); }
    }

    public bool HelpShown => _help is not null;

    public void CloseHelp()
    {
        var help = _help;
        _help = null;
        try { help?.Close(); } catch (InvalidOperationException) { }
    }

    /// <summary>After an update, once: a short note of what the new version brings. A first install has its welcome instead.</summary>
    private void ShowWhatsNew(bool fresh)
    {
        var version = AppInfo.Version.ToString();
        if (Settings.SeenVersion == version) return;
        Settings.SeenVersion = version;
        SaveSettings();
        if (fresh || AppInfo.Latest.Count == 0) return;
        try { new Views.WhatsNewWindow(version, AppInfo.Latest, ShowSettings).Show(); }
        catch (Exception e) { Log.Write("news", e); }
    }

    public async Task LoadAsync(EngineInfo engine)
    {
        Loading = engine;
        EngineProblem = null;
        Raise();
        try
        {
            await Task.Run(() => Listener.Use(engine, Store.FolderOf(engine)));
            Settings.EngineId = engine.Id;
            SaveSettings();
            Log.Write("engine", $"{engine.Name} loaded");
        }
        catch (Exception e)
        {
            EngineProblem = $"{engine.Name} didn't start: {e.Message}";
            Log.Write("engine", e);
        }
        finally
        {
            Loading = null;
            HandsFree.Refresh(restart: true);
            Raise();
        }
    }

    public async Task DownloadAsync(EngineInfo engine)
    {
        if (Downloads.ContainsKey(engine.Id)) return;
        var cts = new CancellationTokenSource();
        Downloads[engine.Id] = new Download(engine, new EngineProgress(0, engine.ArchiveBytes, "Starting"), cts);
        EngineProblem = null; // a new try: the last one's trouble is no longer true
        Raise();
        var shown = DateTime.MinValue;
        var stage = "";
        var progress = new Progress<EngineProgress>(p =>
        {
            if (Downloads.TryGetValue(engine.Id, out var d)) Downloads[engine.Id] = d with { Progress = p };
            // The window is redrawn a few times a second, not for every megabyte: buttons stay clickable and the keys quick.
            if (p.Stage == stage && DateTime.UtcNow - shown < TimeSpan.FromMilliseconds(300)) return;
            stage = p.Stage;
            shown = DateTime.UtcNow;
            Changed?.Invoke();
        });
        try
        {
            await Store.InstallAsync(engine, progress, cts.Token);
            Downloads.Remove(engine.Id);
            // The first engine, or a newly downloaded one when nothing is loaded, goes into use right away.
            if (!Listener.Ready || Listener.Engine?.Id == engine.Id) await LoadAsync(engine);
        }
        catch (OperationCanceledException) { Downloads.Remove(engine.Id); }
        catch (Exception e)
        {
            Downloads.Remove(engine.Id);
            EngineProblem = EngineStore.DiskFull(e) ? $"There isn't enough room on this disk for {engine.Name}: about {Math.Max(1, engine.ArchiveBytes * 2.4 / 1e9):0.#} GB is needed. Free some space and try again."
                : e is HttpRequestException or IOException or TimeoutException ? $"{engine.Name} couldn't download: the connection dropped. Check the internet and press Download again."
                : e is UnauthorizedAccessException ? $"Windows didn't let Dilo save {engine.Name}. An antivirus may be holding the file; try again in a moment."
                : e.Message;
            Log.Write("download", e);
        }
        finally { Raise(); }
    }

    public void Remove(EngineInfo engine)
    {
        if (Listener.Engine?.Id == engine.Id) return; // the one in use stays
        Store.Remove(engine);
        Raise();
    }

    public void SaveSettings()
    {
        try { Settings.Save(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("settings", e); }
    }

    public void SetTalkKey(TalkKey key, Dilo.Core.Input.Shortcut? own = null)
    {
        Settings.TalkKey = key;
        if (own is not null) Settings.CustomShortcut = own.Keys.ToArray();
        Hook.Shortcut = Settings.Shortcut;
        Hook.CommandShortcut = Settings.CommandShortcut; // it moves out of the way if the two would be the same
        Hook.SendShortcut = Settings.SendKey ? Settings.SendShortcut : null;
        Hook.Install();
        SaveSettings();
        Raise();
    }

    /// <summary>Sets the keys held to give a command. <paramref name="own"/>: the person recorded them.</summary>
    public void SetCommandKey(Dilo.Core.Input.Shortcut keys, bool own = false)
    {
        Settings.CommandShortcutKeys = keys.Keys.ToArray();
        if (own) Settings.CustomCommandShortcut = keys.Keys.ToArray();
        Hook.CommandShortcut = Settings.CommandShortcut;
        Hook.SendShortcut = Settings.SendKey ? Settings.SendShortcut : null;
        Hook.Install();
        SaveSettings();
        Raise();
    }

    /// <summary>Sets the keys held to dictate straight to a chat elsewhere, or switches that key on or off.</summary>
    public void SetSendKey(Dilo.Core.Input.Shortcut? keys = null, bool own = false, bool? on = null)
    {
        if (keys is not null)
        {
            Settings.SendShortcutKeys = keys.Keys.ToArray();
            if (own) Settings.CustomSendShortcut = keys.Keys.ToArray();
        }
        if (on is { } use) Settings.SendKey = use;
        Hook.SendShortcut = Settings.SendKey ? Settings.SendShortcut : null;
        Hook.Install();
        SaveSettings();
        Raise();
    }

    public void SetAi(Dilo.Core.Ai.AiChoice ai)
    {
        Settings.Ai = ai;
        SaveSettings();
        AiLink.Problem = null;
        _ = AiLink.RefreshAsync();
    }

    /// <summary>Shows the AI's latest problem in the window (or clears it once the AI answers again).</summary>
    private int _aiFailures;
    private bool _aiSaid;

    public void ReportAiProblem(string? problem)
    {
        // The window is usually closed: after two in a row the pill says, once, why the words come uncleaned.
        if (problem is null) { _aiFailures = 0; _aiSaid = false; }
        else if (++_aiFailures >= 2 && !_aiSaid)
        {
            _aiSaid = true;
            var name = Settings.Ai == Dilo.Core.Ai.AiChoice.ChatGpt ? "ChatGPT" : "Claude";
            Application.Current?.Dispatcher.BeginInvoke(async () =>
            {
                await Task.Delay(2200); // after "Typed"
                Pill.Message($"{name} isn't answering, so Dilo is typing without AI clean-up for now. Open Dilo to see why.", 6);
            });
            // A sign-in that ran out shows as "Sign in" in the window, not as "Ready".
            _ = AiLink.RefreshAsync();
        }
        if (AiLink.Problem == problem) return;
        AiLink.Problem = problem;
        if (problem is not null) Log.Write("ai", problem);
        Raise();
    }

    public void SetPaused(bool paused)
    {
        Settings.Paused = paused;
        Hook.Enabled = !paused; // paused, the keys are the apps' own again
        SaveSettings();
        HandsFree.Refresh();
        Raise();
    }

    /// <summary>Listening all the time for commands, with no key held.</summary>
    public void SetHandsFree(bool on)
    {
        Settings.HandsFree = on;
        SaveSettings();
        HandsFree.Refresh();
        if (on && HandsFree.On) Pill.Message("Hands-free is on. Say “show numbers”, “click …”, “type …”.", 3.5);
        else if (on && !Listener.Ready) Pill.Message("Hands-free starts once the voice engine is ready.", 3);
        else if (!on) { Navigator.HideMarks(); Pill.Message("Hands-free is off. The microphone is closed.", 2); }
        Raise();
    }

    /// <summary>Looks for a newer Dilo; false if GitHub couldn't be asked.</summary>
    public async Task<bool> CheckForUpdateAsync(TimeSpan delay, bool notify = true)
    {
        try
        {
            if (delay > TimeSpan.Zero) await Task.Delay(delay);
            var found = await Updater.CheckAsync();
            if (found is null || found.Version == Update?.Version) return true;
            Update = found;
            ReadyInstaller = null; // an older one, if any
            if (notify) Tray?.Notify($"Dilo {found.Version} is available", "Click here, then press Update at the top.");
            Raise();
            return true;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            Log.Write("update", e);
            return false;
        }
    }

    public void ShowSettings()
    {
        if (_window is null)
        {
            _window = new SettingsWindow(this);
            _window.Closed += (_, _) => _window = null;
            _window.Show();
        }
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    public SettingsWindow? Window => _window;

    public void Quit()
    {
        Dispose();
        Application.Current.Shutdown();
    }

    public void Dispose()
    {
        _renewHook.Stop();
        _updateTimer.Stop();
        Dictation.Cancel();
        HandsFree.Dispose();
        Navigator.HideMarks();
        Navigator.MarksWindow?.Close();
        AiLink.Dispose();
        Hook.Dispose();
        Tray?.Dispose();
        Tray = null;
        _window?.Close();
        Pill.Close();
        Listener.Dispose();
    }
}
