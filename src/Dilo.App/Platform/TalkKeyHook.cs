using System.Runtime.InteropServices;
using Dilo.Core.Storage;
using static Dilo.App.Platform.Native;

namespace Dilo.App.Platform;

/// <summary>
/// Watches the keyboard for the talk key: <see cref="Down"/> when it's pressed, <see cref="Up"/> when it's let go.
/// Ctrl + Win is never swallowed, so Windows shortcuts keep working: if another key joins in (Ctrl + Win + D),
/// the dictation is dropped (<see cref="Spoiled"/>). When Win is let go after talking, Dilo presses an unused
/// key first so Windows doesn't open the Start menu. Single talk keys (Right Alt, Right Ctrl, F8) are swallowed.
/// </summary>
internal sealed class TalkKeyHook : IDisposable
{
    private readonly HookProc _proc; // kept alive: Windows calls it
    private IntPtr _hook;
    private bool _ctrl, _win, _active, _spoiled, _maskWin, _single;

    public TalkKey Key { get; set; }
    /// <summary>For CI checks: react to keys sent by another program too (normally only real key presses count).</summary>
    public bool AcceptInjected { get; set; }

    public event Action? Down, Up, Spoiled, Escape;

    public TalkKeyHook(TalkKey key)
    {
        Key = key;
        _proc = Proc;
        Install();
    }

    /// <summary>Puts the hook in place again. Windows drops a hook that once answered too slowly, so Dilo renews it now and then.</summary>
    public void Install()
    {
        if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
        _hook = SetWindowsHookExW(WH_KEYBOARD_LL, _proc, GetModuleHandleW(null), 0);
        if (_hook == IntPtr.Zero) throw new InvalidOperationException($"Windows refused the keyboard hook (error {Marshal.GetLastWin32Error()}).");
        _ctrl = _win = _active = _spoiled = _maskWin = _single = false;
    }

    private IntPtr Proc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var k = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            var ours = k.dwExtraInfo == DiloMark;
            var injected = (k.flags & LLKHF_INJECTED) != 0;
            if (!ours && (!injected || AcceptInjected))
            {
                var msg = (int)wParam;
                var down = msg is WM_KEYDOWN or WM_SYSKEYDOWN;
                try
                {
                    if (Handle((ushort)k.vkCode, down)) return 1;
                }
                catch (Exception e) { Log.Write("hook", e); }
            }
        }
        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    /// <summary>True to swallow the key.</summary>
    private bool Handle(ushort vk, bool down)
    {
        if (Key == TalkKey.CtrlWin) return HandleCtrlWin(vk, down);

        var talk = Key switch
        {
            TalkKey.RightAlt => VK_RMENU,
            TalkKey.RightCtrl => VK_RCONTROL,
            TalkKey.F8 => VK_F8,
            _ => (ushort)0,
        };
        if (vk == talk)
        {
            if (down && !_single) { _single = true; Raise(Down); }
            else if (!down && _single) { _single = false; Raise(Up); }
            return true; // swallowed, including key repeats while held
        }
        if (_single && down && vk == VK_ESCAPE) { _single = false; Raise(Escape); return true; }
        return false;
    }

    private bool HandleCtrlWin(ushort vk, bool down)
    {
        var isCtrl = vk is VK_LCONTROL or VK_RCONTROL or VK_CONTROL;
        var isWin = vk is VK_LWIN or VK_RWIN;
        if (!isCtrl && !isWin)
        {
            if (!down) return false;
            if (_active)
            {
                _active = false;
                _spoiled = true;
                if (vk == VK_ESCAPE) { Raise(Escape); return true; }
                // A shortcut like Ctrl + Win + D: it's for Windows, not for Dilo.
                _maskWin = false;
                Raise(Spoiled);
            }
            else if (_ctrl || _win) _spoiled = true;
            return false;
        }

        if (isCtrl) _ctrl = down; else _win = down;

        if (_ctrl && _win && !_active && !_spoiled)
        {
            _active = true;
            _maskWin = true;
            Raise(Down);
        }
        else if (_active && !(_ctrl && _win))
        {
            _active = false;
            Raise(Up);
        }
        if (!_ctrl && !_win) _spoiled = false;

        if (isWin && !down && _maskWin)
        {
            _maskWin = false;
            // Win is still down for Windows: press and let go an unused key, then let Win go ourselves.
            Send(Native.Key(VK_MASK, false), Native.Key(VK_MASK, true), Native.Key(vk, true));
            return true;
        }
        return false;
    }

    /// <summary>Events run after the hook has answered Windows: the hook must never be slow.</summary>
    private static void Raise(Action? a)
    {
        if (a is null) return;
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(a);
    }

    public void Dispose()
    {
        if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
    }
}
