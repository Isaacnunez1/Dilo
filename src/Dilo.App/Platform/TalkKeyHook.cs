using System.Runtime.InteropServices;
using Dilo.Core.Input;
using static Dilo.App.Platform.Native;

namespace Dilo.App.Platform;

/// <summary>
/// Watches the keyboard (and, when a shortcut uses one of its buttons, the mouse) for Dilo's shortcuts (dictate, command, send) and raises <see cref="Down"/> when one is held,
/// <see cref="Up"/> when it's let go, each saying which. What to do with each key comes from <see cref="ShortcutMatcher"/> (see its notes); this class only
/// talks to Windows. It also records a new shortcut: while recording, every key is hidden from Windows and apps.
/// </summary>
internal sealed class TalkKeyHook : IDisposable
{
    private readonly HookProc _proc; // kept alive: Windows calls it
    private readonly ShortcutPair _keys;
    private IntPtr _hook;
    // A mouse button as a shortcut. It only counts once it has been held a moment: a quick click is still a click.
    private readonly HookProc _mouseProc;
    private IntPtr _mouseHook;
    private ushort _mousePending, _mouseHeld;
    private readonly System.Windows.Threading.DispatcherTimer _mouseWait = new() { Interval = TimeSpan.FromMilliseconds(180) };
    private Action<Shortcut?>? _recording;
    private readonly List<ushort> _recorded = [];
    private readonly HashSet<ushort> _recordHeld = [];

    public Shortcut Shortcut
    {
        get => _keys.Dictate.Shortcut;
        set { _keys.Dictate.Shortcut = value; InstallMouse(); EndTap(); HotKeys(changed: true); }
    }

    public Shortcut CommandShortcut
    {
        get => _keys.Command.Shortcut;
        set { _keys.Command.Shortcut = value; InstallMouse(); EndTap(); HotKeys(changed: true); }
    }

    /// <summary>The "send to a chat" shortcut; null switches that key off.</summary>
    public Shortcut? SendShortcut
    {
        get => _keys.SendShortcut;
        set { _keys.SendShortcut = value; InstallMouse(); EndTap(); HotKeys(changed: true); }
    }

    /// <summary>For CI checks: react to keys sent by another program too (normally only real key presses count).</summary>
    public bool AcceptInjected { get; set; }

    public event Action<KeyRole>? Down, Up, Spoiled, Escape;

    // ---- When an app run as administrator is in front ----
    // Windows doesn't show such an app's keys to an ordinary program: the hook above isn't called at all, the shortcut
    // goes to the app, and Dilo hears nothing. A hot key registered with Windows is still told to Dilo, and kept from
    // the app. It only says "pressed", never "let go", so there the shortcut is pressed once to start and once more
    // to finish. Only a shortcut with an ordinary key in it can be a hot key (Ctrl + Tab, F9), not Ctrl + Win.
    private const int HotKeyBase = 0x4D10, HotKeyEscape = 0x4D1F, WM_HOTKEY = 0x0312;
    private readonly Dictionary<int, KeyRole> _hotKeys = [];
    private KeyRole? _tapped;
    private System.Windows.Threading.Dispatcher? _thread;

    /// <summary>The role being listened for after one press, until the next; null when keys are held as usual.</summary>
    public KeyRole? Tapped => _tapped;

    /// <summary>Asked when the shortcut is pressed again: false when Dilo stopped listening by itself meanwhile.</summary>
    public Func<bool>? StillListening { get; set; }

    /// <summary>For CI checks: take a hot key whatever is in front (normally only with an administrator's app there).</summary>
    public bool TapAnywhere
    {
        get => _tapAnywhere;
        set { _tapAnywhere = value; HotKeys(); }
    }
    private bool _tapAnywhere;

    /// <summary>
    /// Off while Dilo is paused: every key and mouse button goes to the apps untouched, as if Dilo weren't running
    /// (Ctrl + Tab changes tabs again, the middle button pans again).
    /// </summary>
    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value) return;
            _enabled = value;
            _keys.Reset();
            _mouseWait.Stop();
            _mousePending = _mouseHeld = 0;
            if (!value) EndTap();
            HotKeys();
        }
    }
    private bool _enabled = true;

    /// <summary>The dictation started by one press is over (finished, cancelled, or it stopped by itself): the keys are held as usual again.</summary>
    public void TapOver() => EndTap();

    /// <summary>Can this shortcut still be caught with an administrator's app in front?</summary>
    public static bool WorksOverAdminApps(Shortcut? s) => s?.Main is { } main && !Keys.IsMouse(main) && main is not (Keys.LShift or Keys.RShift or Keys.LCtrl or Keys.RCtrl or Keys.LAlt or Keys.RAlt or Keys.RWin or Keys.CapsLock);

    private bool _hotKeysOn;
    private IntPtr _frontSeen;
    private bool _frontElevated;
    private readonly System.Windows.Threading.DispatcherTimer _watchFront = new() { Interval = TimeSpan.FromMilliseconds(200) };

    /// <summary>
    /// The hot keys are Dilo's only while an administrator's window is in front. Anywhere else the hook has the
    /// shortcut; and a hot key left registered there would swallow the very keys Dilo presses for the person
    /// ("next tab" is Ctrl + Tab) and the shortcut itself whenever the hook was a moment late.
    /// </summary>
    private bool WantHotKeys()
    {
        if (!_enabled) return false;
        if (_tapAnywhere || _tapped is not null) return true;
        if (SelfElevated()) return false;
        var front = GetForegroundWindow();
        if (front != _frontSeen)
        {
            _frontSeen = front;
            _frontElevated = front != IntPtr.Zero && ForegroundApp().Elevated;
        }
        return _frontElevated;
    }

    private void HotKeys(bool changed = false)
    {
        if (_thread is null) return;
        var want = WantHotKeys();
        if (want == _hotKeysOn && !changed) return;
        foreach (var id in _hotKeys.Keys) UnregisterHotKey(IntPtr.Zero, id);
        _hotKeys.Clear();
        _hotKeysOn = want;
        if (!want) return;
        var all = new (KeyRole Role, Shortcut? Shortcut)[] { (KeyRole.Dictate, _keys.Dictate.Shortcut), (KeyRole.Command, _keys.Command.Shortcut), (KeyRole.Send, _keys.SendShortcut) };
        foreach (var (role, shortcut) in all)
        {
            if (!WorksOverAdminApps(shortcut)) continue;
            uint mods = 0x4000; // told once for a press, however long it's held
            foreach (var m in shortcut!.Modifiers) mods |= m switch { Keys.Alt => 1u, Keys.Ctrl => 2u, Keys.Shift => 4u, _ => 8u };
            var id = HotKeyBase + (int)role;
            // Refused when another program has the same hot key: then it's as before.
            if (RegisterHotKey(IntPtr.Zero, id, mods, shortcut.Main!.Value)) _hotKeys[id] = role;
        }
    }

    private void EndTap()
    {
        if (_tapped is null) return;
        _tapped = null;
        UnregisterHotKey(IntPtr.Zero, HotKeyEscape);
    }

    private void OnThreadMessage(ref System.Windows.Interop.MSG msg, ref bool handled)
    {
        if (msg.message != WM_HOTKEY || msg.hwnd != IntPtr.Zero) return;
        // Nothing thrown here may get out: this runs outside what catches Dilo's other errors, and would end it.
        try { OnHotKey((int)msg.wParam, ref handled); }
        catch (Exception e) { Log.Write("hot key", e); }
    }

    private void OnHotKey(int id, ref bool handled)
    {
        if (id == HotKeyEscape)
        {
            handled = true;
            if (_tapped is not { } listening) return;
            EndTap();
            Escape?.Invoke(listening);
            return;
        }
        if (!_hotKeys.TryGetValue(id, out var role)) return;
        handled = true;
        if (_recording is not null) return;
        if (_tapped is { } now)
        {
            if (StillListening?.Invoke() != false)
            {
                // The second press: done talking. (Another of Dilo's shortcuts meanwhile is left alone.)
                if (now != role) return;
                EndTap();
                Up?.Invoke(role);
                return;
            }
            EndTap(); // it had stopped by itself: this press starts afresh
        }
        // In an ordinary app the hook has the shortcut, and hides it before Windows would tell of a hot key.
        if (!TapAnywhere && (SelfElevated() || !ForegroundApp().Elevated)) return;
        _tapped = role;
        RegisterHotKey(IntPtr.Zero, HotKeyEscape, 0x4000, Keys.Escape); // Esc cancels, as ever
        Down?.Invoke(role);
        if (StillListening?.Invoke() == false) EndTap(); // it couldn't start (busy, no voice engine yet)
    }

    public TalkKeyHook(Shortcut dictate, Shortcut command, Shortcut? send = null)
    {
        _keys = new ShortcutPair(dictate, command, send) { IsDown = IsDown };
        _proc = Proc;
        _mouseProc = MouseProc;
        _mouseWait.Tick += (_, _) =>
        {
            _mouseWait.Stop();
            if (_mousePending == 0) return;
            // Still held: it's the shortcut.
            _mouseHeld = _mousePending;
            _mousePending = 0;
            Feed(_mouseHeld, true);
        };
        Install();
        // Hot keys come to the thread that asked for them: Dilo's own.
        if (System.Windows.Application.Current is { } app)
        {
            _thread = app.Dispatcher;
            System.Windows.Interop.ComponentDispatcher.ThreadPreprocessMessage += OnThreadMessage;
            HotKeys();
            _watchFront.Tick += (_, _) => { try { HotKeys(); } catch (Exception e) { Log.Write("hot key", e); } };
            _watchFront.Start();
        }
    }

    /// <summary>The mouse is only watched while a shortcut uses one of its buttons, or one is being recorded.</summary>
    private void InstallMouse()
    {
        if (_mouseHook != IntPtr.Zero) UnhookWindowsHookEx(_mouseHook);
        _mouseHook = IntPtr.Zero;
        _mouseWait.Stop();
        _mousePending = _mouseHeld = 0;
        if (_recording is null && !_keys.UsesMouse) return;
        _mouseHook = SetWindowsHookExW(WH_MOUSE_LL, _mouseProc, GetModuleHandleW(null), 0);
        if (_mouseHook == IntPtr.Zero) Log.Write("hook", $"Windows refused the mouse hook (error {Marshal.GetLastWin32Error()}).");
    }

    private void Feed(ushort vk, bool down)
    {
        _keys.Key(vk, down, out var signals);
        foreach (var (role, signal) in signals) Raise(role, signal);
    }

    private IntPtr MouseProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        var message = (int)wParam;
        if (nCode >= 0 && (_enabled || _recording is not null) && message is WM_MBUTTONDOWN or WM_MBUTTONUP or WM_XBUTTONDOWN or WM_XBUTTONUP)
        {
            var m = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
            if (m.dwExtraInfo != DiloMark && ((m.flags & LLMHF_INJECTED) == 0 || AcceptInjected))
            {
                var vk = message is WM_MBUTTONDOWN or WM_MBUTTONUP ? Keys.MouseMiddle : (m.mouseData >> 16) == 1 ? Keys.MouseBack : Keys.MouseForward;
                var down = message is WM_MBUTTONDOWN or WM_XBUTTONDOWN;
                try
                {
                    if (_recording is not null) { RecordKey(vk, down); return 1; }
                    if (down && _mousePending == 0 && _mouseHeld == 0 && _keys.Ready(vk))
                    {
                        _mousePending = vk;
                        _mouseWait.Start();
                        return 1;
                    }
                    if (!down && _mousePending == vk)
                    {
                        // Let go at once: an ordinary click, given back to the app under the mouse.
                        _mouseWait.Stop();
                        _mousePending = 0;
                        var x = vk == Keys.MouseMiddle ? 0 : vk == Keys.MouseBack ? 1 : 2;
                        // Once the hook has answered Windows, never from inside it.
                        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                            Send(Mouse(x == 0 ? MOUSEEVENTF_MIDDLEDOWN : MOUSEEVENTF_XDOWN, x), Mouse(x == 0 ? MOUSEEVENTF_MIDDLEUP : MOUSEEVENTF_XUP, x)));
                        return 1;
                    }
                    if (!down && _mouseHeld == vk)
                    {
                        _mouseHeld = 0;
                        Feed(vk, false);
                        return 1;
                    }
                }
                catch (Exception e) { Log.Write("hook", e); }
            }
        }
        return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    /// <summary>Puts the hook in place again. Windows drops a hook that once answered too slowly, so Dilo renews it now and then.</summary>
    public void Install()
    {
        if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
        _hook = SetWindowsHookExW(WH_KEYBOARD_LL, _proc, GetModuleHandleW(null), 0);
        if (_hook == IntPtr.Zero) throw new InvalidOperationException($"Windows refused the keyboard hook (error {Marshal.GetLastWin32Error()}).");
        _keys.Reset();
        InstallMouse();
    }

    /// <summary>
    /// Records the next keys pressed together: <paramref name="done"/> gets them once all are let go,
    /// or null if Esc was pressed alone (cancel). The talk shortcut doesn't work meanwhile.
    /// </summary>
    public void Record(Action<Shortcut?> done)
    {
        _recorded.Clear();
        _recordHeld.Clear();
        _recording = done;
        InstallMouse(); // a mouse button can be recorded too
    }

    public void StopRecording()
    {
        _recording = null;
        _keys.Reset();
        InstallMouse();
    }

    public bool IsRecording => _recording is not null;

    private IntPtr Proc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && (_enabled || _recording is not null))
        {
            var k = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            var ours = k.dwExtraInfo == DiloMark;
            var injected = (k.flags & LLKHF_INJECTED) != 0;
            // AltGr (Spanish, German, French, UK keyboards) arrives as a made-up Left Ctrl and then Right Alt. The made-up
            // one isn't a key anybody pressed: counted, typing @ or { would look like Ctrl + Alt.
            var madeUp = k.vkCode == Keys.LCtrl && k.scanCode == 0x21D;
            if (!ours && !madeUp && (!injected || AcceptInjected))
            {
                var down = (int)wParam is WM_KEYDOWN or WM_SYSKEYDOWN;
                var vk = (ushort)k.vkCode;
                try
                {
                    if (_recording is not null) { RecordKey(vk, down); return 1; }
                    var verdict = _keys.Key(vk, down, out var signals);
                    foreach (var (role, signal) in signals) Raise(role, signal);
                    switch (verdict)
                    {
                        case Verdict.Swallow:
                            return 1;
                        case Verdict.SwallowAndMask:
                            // The key is still down for Windows: press and let go an unused key, then let it go ourselves.
                            Send(Key(VK_MASK, false), Key(VK_MASK, true), Key(vk, true));
                            return 1;
                    }
                }
                catch (Exception e) { Log.Write("hook", e); }
            }
        }
        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    private void RecordKey(ushort vk, bool down)
    {
        // Windows sends Ctrl, Shift and Alt with their side; the generic codes come only from other programs.
        if (vk is Keys.Ctrl) vk = Keys.LCtrl;
        else if (vk is Keys.Shift) vk = Keys.LShift;
        else if (vk is Keys.Alt) vk = Keys.LAlt;
        if (down)
        {
            if (_recordHeld.Add(vk) && !_recorded.Contains(vk)) _recorded.Add(vk);
            return;
        }
        _recordHeld.Remove(vk);
        if (_recordHeld.Count > 0) return;
        var done = _recording;
        _recording = null;
        _keys.Reset();
        var result = _recorded is [Keys.Escape] ? null : Shortcut.FromPressed(_recorded.ToList());
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            done?.Invoke(result);
            // Not from inside the hook itself: the mouse is let go of again unless the new shortcut uses it.
            if (_recording is null) InstallMouse();
        });
    }

    /// <summary>Events run after the hook has answered Windows: the hook must never be slow.</summary>
    private void Raise(KeyRole role, Signal signal)
    {
        // Pressed once over an administrator's app, and now held in an ordinary one: letting go finishes it.
        if (_tapped is { } tapped)
        {
            if (signal == Signal.Down) return;
            // Another of Dilo's shortcuts, touched meanwhile, has nothing to do with the one being talked into.
            if (tapped != role) return;
            _thread?.BeginInvoke(EndTap);
        }
        var a = signal switch
        {
            Signal.Down => Down,
            Signal.Up => Up,
            Signal.Spoiled => Spoiled,
            Signal.Escape => Escape,
            _ => null,
        };
        if (a is not null) System.Windows.Application.Current?.Dispatcher.BeginInvoke(a, role);
    }

    public void Dispose()
    {
        _recording = null;
        if (_thread is not null)
        {
            System.Windows.Interop.ComponentDispatcher.ThreadPreprocessMessage -= OnThreadMessage;
            foreach (var id in _hotKeys.Keys) UnregisterHotKey(IntPtr.Zero, id);
            UnregisterHotKey(IntPtr.Zero, HotKeyEscape);
            _hotKeys.Clear();
        }
        _watchFront.Stop();
        if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
        if (_mouseHook != IntPtr.Zero) UnhookWindowsHookEx(_mouseHook);
        _mouseHook = IntPtr.Zero;
        _mouseWait.Stop();
    }
}
