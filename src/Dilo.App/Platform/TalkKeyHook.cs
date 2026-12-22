using System.Runtime.InteropServices;
using Dilo.Core.Input;
using static Dilo.App.Platform.Native;

namespace Dilo.App.Platform;

/// <summary>
/// Watches the keyboard for Dilo's two shortcuts (dictate, command) and raises <see cref="Down"/> when one is held,
/// <see cref="Up"/> when it's let go, each saying which. What to do with each key comes from <see cref="ShortcutMatcher"/> (see its notes); this class only
/// talks to Windows. It also records a new shortcut: while recording, every key is hidden from Windows and apps.
/// </summary>
internal sealed class TalkKeyHook : IDisposable
{
    private readonly HookProc _proc; // kept alive: Windows calls it
    private readonly ShortcutPair _keys;
    private IntPtr _hook;
    private Action<Shortcut?>? _recording;
    private readonly List<ushort> _recorded = [];
    private readonly HashSet<ushort> _recordHeld = [];

    public Shortcut Shortcut
    {
        get => _keys.Dictate.Shortcut;
        set => _keys.Dictate.Shortcut = value;
    }

    public Shortcut CommandShortcut
    {
        get => _keys.Command.Shortcut;
        set => _keys.Command.Shortcut = value;
    }

    /// <summary>The "send to a chat" shortcut; null switches that key off.</summary>
    public Shortcut? SendShortcut
    {
        get => _keys.SendShortcut;
        set => _keys.SendShortcut = value;
    }

    /// <summary>For CI checks: react to keys sent by another program too (normally only real key presses count).</summary>
    public bool AcceptInjected { get; set; }

    public event Action<KeyRole>? Down, Up, Spoiled, Escape;

    public TalkKeyHook(Shortcut dictate, Shortcut command, Shortcut? send = null)
    {
        _keys = new ShortcutPair(dictate, command, send);
        _proc = Proc;
        Install();
    }

    /// <summary>Puts the hook in place again. Windows drops a hook that once answered too slowly, so Dilo renews it now and then.</summary>
    public void Install()
    {
        if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
        _hook = SetWindowsHookExW(WH_KEYBOARD_LL, _proc, GetModuleHandleW(null), 0);
        if (_hook == IntPtr.Zero) throw new InvalidOperationException($"Windows refused the keyboard hook (error {Marshal.GetLastWin32Error()}).");
        _keys.Reset();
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
    }

    public void StopRecording()
    {
        _recording = null;
        _keys.Reset();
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
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => done?.Invoke(result));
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
    }
}
