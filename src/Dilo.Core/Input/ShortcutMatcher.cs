namespace Dilo.Core.Input;

/// <summary>What the keyboard hook does with a key: let Windows have it, hide it, or hide it and mask its release.</summary>
public enum Verdict
{
    Pass,
    Swallow,
    /// <summary>Hide this key-up, press an unused key, then let this key go: so letting go of Win doesn't open Start,
    /// or Alt doesn't open an app's menu bar, after a key Windows never saw.</summary>
    SwallowAndMask,
}

/// <summary>What happened to the dictation.</summary>
public enum Signal { None, Down, Up, Spoiled, Escape }

/// <summary>
/// Follows the keyboard and tells when the talk shortcut is held and let go. Pure logic, no Windows calls:
/// the keyboard hook feeds it every key and does what it says.
/// <list type="bullet">
/// <item>Ctrl, Shift, Alt, Win only (Ctrl + Win): never hidden, so shortcuts still work; another key joining in
/// (Ctrl + Win + D) drops the dictation.</item>
/// <item>With another key (Ctrl + Space, F9, Right Alt): that key is hidden from apps while it starts a dictation.</item>
/// <item>Esc while talking cancels, and is hidden.</item>
/// </list>
/// </summary>
public sealed class ShortcutMatcher
{
    private Shortcut _shortcut;
    private ushort[] _mods = [];
    private bool[] _held = [];
    private ushort? _main;
    private bool _active, _spoiled, _mainDown, _maskPending;

    public ShortcutMatcher(Shortcut shortcut)
    {
        _shortcut = shortcut;
        Reset();
    }

    public Shortcut Shortcut
    {
        get => _shortcut;
        set { _shortcut = value; Reset(); }
    }

    public bool Active => _active;

    /// <summary>Another shortcut has these keys: this one stays out of it until they're let go.</summary>
    public void Drop()
    {
        _active = false;
        if (_main is null) _spoiled = true;
    }

    /// <summary>Pressing this key now would start it: it's the shortcut's own key, and Ctrl, Shift, Alt, Win are held as it asks.</summary>
    public bool Ready(ushort vk) => _main is { } main && Keys.Matches(main, vk) && AllHeld && !_active && !Extra;

    /// <summary>
    /// A Ctrl, Shift, Alt or Win that isn't part of this shortcut is held: the key is then another shortcut altogether
    /// (Ctrl + Shift + Tab is not Ctrl + Tab; Shift + F9 is not F9) and is left to the app.
    /// </summary>
    public bool Extra { get; set; }

    /// <summary>Windows says this key isn't down after all (it was let go where Dilo couldn't see: over an administrator's window).</summary>
    public void Unhold(ushort vk)
    {
        for (var i = 0; i < _mods.Length; i++) if (Keys.Matches(_mods[i], vk)) _held[i] = false;
        if (!AnyHeld) _spoiled = false;
    }

    public void Reset()
    {
        _mods = _shortcut.Modifiers.ToArray();
        _held = new bool[_mods.Length];
        _main = _shortcut.Main;
        _active = _spoiled = _mainDown = _maskPending = false;
    }

    private int ModIndex(ushort vk) => Array.FindIndex(_mods, m => Keys.Matches(m, vk));
    private bool AllHeld => _held.All(h => h);
    private bool AnyHeld => _held.Any(h => h);

    public Verdict Key(ushort vk, bool down, out Signal signal)
    {
        signal = Signal.None;
        if (_shortcut.Keys.Count == 0) return Verdict.Pass;
        var mi = ModIndex(vk);
        return _main is null ? ModifiersOnly(vk, down, mi, ref signal) : WithMain(vk, down, mi, ref signal);
    }

    private Verdict ModifiersOnly(ushort vk, bool down, int mi, ref Signal signal)
    {
        if (mi < 0)
        {
            if (!down) return Verdict.Pass;
            if (_active)
            {
                _active = false;
                _spoiled = true;
                if (vk == Keys.Escape) { signal = Signal.Escape; return Verdict.Swallow; }
                // A shortcut like Ctrl + Win + D: it's for Windows, not for Dilo.
                _maskPending = false;
                signal = Signal.Spoiled;
            }
            else if (AnyHeld) _spoiled = true;
            return Verdict.Pass;
        }

        _held[mi] = down;
        if (AllHeld && !_active && !_spoiled)
        {
            _active = true;
            _maskPending = true;
            signal = Signal.Down;
        }
        else if (_active && !AllHeld)
        {
            _active = false;
            signal = Signal.Up;
        }
        if (!AnyHeld) _spoiled = false;
        return Release(vk, down);
    }

    private Verdict WithMain(ushort vk, bool down, int mi, ref Signal signal)
    {
        if (mi >= 0)
        {
            _held[mi] = down;
            if (_active && !down) { _active = false; signal = Signal.Up; }
            return Release(vk, down);
        }
        if (Keys.Matches(_main!.Value, vk))
        {
            if (down)
            {
                if (_mainDown) return Verdict.Swallow; // held: Windows repeats the key; keep hiding it
                if (!AllHeld || Extra) return Verdict.Pass;
                _mainDown = _active = true;
                _maskPending = _mods.Length > 0;
                signal = Signal.Down;
                return Verdict.Swallow;
            }
            if (!_mainDown) return Verdict.Pass;
            _mainDown = false;
            if (_active) { _active = false; signal = Signal.Up; }
            return Verdict.Swallow;
        }
        if (down && _active)
        {
            _active = false;
            if (vk == Keys.Escape) { signal = Signal.Escape; return Verdict.Swallow; }
            signal = Signal.Spoiled;
        }
        return Verdict.Pass;
    }

    /// <summary>A Win or Alt of the shortcut let go after a dictation: masked, once.</summary>
    private Verdict Release(ushort vk, bool down)
    {
        if (down) return Verdict.Pass;
        if (_maskPending && Keys.NeedsMask(vk))
        {
            if (!AnyHeld) _maskPending = false;
            return Verdict.SwallowAndMask;
        }
        if (!AnyHeld) _maskPending = false;
        return Verdict.Pass;
    }
}
