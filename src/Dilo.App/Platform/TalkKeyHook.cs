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
        set { _keys.Dictate.Shortcut = value; InstallMouse(); }
    }

    public Shortcut CommandShortcut
    {
        get => _keys.Command.Shortcut;
        set { _keys.Command.Shortcut = value; InstallMouse(); }
    }

    /// <summary>The "send to a chat" shortcut; null switches that key off.</summary>
    public Shortcut? SendShortcut
    {
        get => _keys.SendShortcut;
        set { _keys.SendShortcut = value; InstallMouse(); }
    }

    /// <summary>For CI checks: react to keys sent by another program too (normally only real key presses count).</summary>
    public bool AcceptInjected { get; set; }

    public event Action<KeyRole>? Down, Up, Spoiled, Escape;

    public TalkKeyHook(Shortcut dictate, Shortcut command, Shortcut? send = null)
    {
        _keys = new ShortcutPair(dictate, command, send);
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
        if (nCode >= 0 && message is WM_MBUTTONDOWN or WM_MBUTTONUP or WM_XBUTTONDOWN or WM_XBUTTONUP)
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
        if (nCode >= 0)
        {
            var k = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            var ours = k.dwExtraInfo == DiloMark;
            var injected = (k.flags & LLKHF_INJECTED) != 0;
            if (!ours && (!injected || AcceptInjected))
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
        if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
        if (_mouseHook != IntPtr.Zero) UnhookWindowsHookEx(_mouseHook);
        _mouseHook = IntPtr.Zero;
        _mouseWait.Stop();
    }
}
