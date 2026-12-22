using System.Runtime.InteropServices;
using Dilo.App.Platform;

namespace Dilo.App.Dictation;

/// <summary>Going back: to the window the person was in, and a window to where it was before Dilo moved it.</summary>
internal sealed partial class Navigator
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Placement
    {
        public int Length, Flags, ShowCmd;
        public int MinX, MinY, MaxX, MaxY;
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")] private static extern bool GetWindowPlacement(IntPtr hwnd, ref Placement placement);
    [DllImport("user32.dll")] private static extern bool SetWindowPlacement(IntPtr hwnd, ref Placement placement);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);

    private IntPtr _cameFrom;
    private (IntPtr Window, Placement Was, DateTime At)? _moved2;

    /// <summary>A command took the person from one window to another: the one they left is where "take me back" goes.</summary>
    public void Left(IntPtr was, IntPtr now)
    {
        if (was != IntPtr.Zero && was != now && !Desk.IsShell(was)) _cameFrom = was;
    }

    /// <summary>Before Dilo moves, sizes or minimizes a window: how it was, for "put it back".</summary>
    private void RememberPlace(IntPtr window)
    {
        var p = new Placement { Length = Marshal.SizeOf<Placement>() };
        if (GetWindowPlacement(window, ref p)) _moved2 = (window, p, DateTime.UtcNow);
    }

    /// <summary>True when a window was moved by voice a moment ago, so "undo that" means the move.</summary>
    public bool JustMoved => _moved2 is { } m && DateTime.UtcNow - m.At < TimeSpan.FromSeconds(60) && IsWindow(m.Window);

    public async Task<bool> TakeBackAsync()
    {
        var to = _cameFrom;
        if (to == IntPtr.Zero || !IsWindow(to)) { host.Pill.Message("Dilo hasn't taken you anywhere yet, so there's nowhere to go back to.", 3.5); return true; }
        var from = Native.GetForegroundWindow();
        if (!await Desk.ShowAsync(to)) { host.Pill.Message("Dilo couldn't bring that window back.", 3); return true; }
        // Said again, it goes the other way: back and forth between the two.
        if (from != IntPtr.Zero && from != to && !Desk.IsShell(from)) _cameFrom = from;
        var title = Desk.Windows().FirstOrDefault(w => w.Handle == to)?.Title;
        host.Pill.Done(title is { Length: > 0 } ? Short(title) : "Back", 1);
        return true;
    }

    public bool PutBack()
    {
        if (_moved2 is not { } m || !IsWindow(m.Window) || DateTime.UtcNow - m.At > TimeSpan.FromMinutes(5))
        {
            host.Pill.Message("There's no window Dilo moved just now to put back.", 3.5);
            return true;
        }
        _settle++;
        var was = m.Was;
        _moved2 = null;
        if (!SetWindowPlacement(m.Window, ref was)) { host.Pill.Message("Windows didn't let Dilo put that window back.", 3.5); return true; }
        // That wasn't where they wanted it: one less reason to think the app's windows belong there.
        host.Pill.Done("Put back", 1);
        return true;
    }
}
