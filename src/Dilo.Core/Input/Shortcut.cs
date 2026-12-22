namespace Dilo.Core.Input;

/// <summary>
/// A talk shortcut: Windows key codes held together (a mouse button counts as a key: the middle one, or a side one). Ctrl, Shift, Alt and Win are stored as "either side"
/// (<see cref="Keys.Ctrl"/> and so on); a single key on its own keeps its side (Right Alt). At most one key that
/// isn't Ctrl, Shift, Alt or Win.
/// </summary>
public sealed record Shortcut
{
    public IReadOnlyList<ushort> Keys { get; }

    public Shortcut(IEnumerable<ushort> keys) => Keys = Order(keys.Distinct()).ToList();

    public Shortcut(params ushort[] keys) : this((IEnumerable<ushort>)keys) { }

    /// <summary>Ctrl, Shift, Alt and Win in the shortcut (either side).</summary>
    public IEnumerable<ushort> Modifiers => Keys.Where(Input.Keys.IsModifier);

    /// <summary>The one other key, if there is one (it may be a one-sided modifier used alone, like Right Alt).</summary>
    public ushort? Main => Keys.Where(k => !Input.Keys.IsModifier(k)).Select(k => (ushort?)k).FirstOrDefault();

    /// <summary>"Ctrl + Shift + Space".</summary>
    public string Name => Keys.Count == 0 ? "Not set" : string.Join(" + ", Keys.Select(Input.Keys.Name));

    public bool Equals(Shortcut? other) => other is not null && Keys.SequenceEqual(other.Keys);
    public override int GetHashCode() => Keys.Aggregate(17, (h, k) => h * 31 + k);
    public override string ToString() => Name;

    /// <summary>
    /// Builds a shortcut from the keys someone pressed together (each with its side).
    /// One key alone keeps its side; in a combination Ctrl, Shift, Alt and Win count on either side.
    /// </summary>
    public static Shortcut FromPressed(IReadOnlyCollection<ushort> pressed) =>
        pressed.Count == 1 ? new Shortcut(pressed) : new Shortcut(pressed.Select(Input.Keys.Generic));

    /// <summary>Why this can't be a talk shortcut, in plain words; null when it can.</summary>
    public string? Problem
    {
        get
        {
            if (Keys.Count == 0) return "Press at least one key.";
            if (Keys.Contains(Input.Keys.Escape)) return "Esc is how you cancel a dictation, so it can't start one.";
            var others = Keys.Where(k => !Input.Keys.IsModifier(k)).ToList();
            if (others.Count > 1) return "Use one key, with Ctrl, Shift, Alt or Win if you like.";
            if (Keys.Count == 1)
            {
                var k = Keys[0];
                if (Input.Keys.IsLeftOrGenericModifier(k) || k is Input.Keys.RWin)
                    return $"{Input.Keys.Name(k)} is used all the time on its own. Add another key, or pick one you don't use alone (like Right Alt, F9 or Caps Lock).";
                if (Input.Keys.Types(k))
                    return $"{Input.Keys.Name(k)} types something. Add Ctrl, Alt or Win to it, or pick a key like F9 or Caps Lock.";
            }
            if (others.Count == 1 && Modifiers.All(m => m == Input.Keys.Shift) && Input.Keys.Types(others[0]))
                return $"Shift + {Input.Keys.Name(others[0])} types something. Use Ctrl, Alt or Win instead.";
            if (Modifiers.Count() == 1 && others.Count == 0 && Keys.Count == 1) return null;
            return null;
        }
    }

    private static IEnumerable<ushort> Order(IEnumerable<ushort> keys) =>
        keys.OrderBy(k => k switch
        {
            Input.Keys.Ctrl => 0,
            Input.Keys.Shift => 1,
            Input.Keys.Alt => 2,
            Input.Keys.Win => 3,
            _ => 4,
        }).ThenBy(k => k);
}

/// <summary>Windows virtual-key codes Dilo needs, with plain names.</summary>
public static class Keys
{
    // Either side ("generic"). Win has no generic code in Windows; Dilo uses Left Win's code to mean either.
    public const ushort Shift = 0x10, Ctrl = 0x11, Alt = 0x12, Win = 0x5B;
    public const ushort LShift = 0xA0, RShift = 0xA1, LCtrl = 0xA2, RCtrl = 0xA3, LAlt = 0xA4, RAlt = 0xA5, LWin = 0x5B, RWin = 0x5C;
    /// <summary>Mouse buttons, by the codes Windows gives them. The left and right buttons can't be a shortcut.</summary>
    public const ushort MouseMiddle = 0x04, MouseBack = 0x05, MouseForward = 0x06;
    public static bool IsMouse(ushort k) => k is MouseMiddle or MouseBack or MouseForward;
    public const ushort Escape = 0x1B, Space = 0x20, Enter = 0x0D, Tab = 0x09, Backspace = 0x08, CapsLock = 0x14, F1 = 0x70;

    public static bool IsModifier(ushort k) => k is Shift or Ctrl or Alt or Win;

    /// <summary>Ctrl, Shift, Alt or Win on its left side or either side: keys everyone uses all the time.</summary>
    public static bool IsLeftOrGenericModifier(ushort k) => k is Shift or Ctrl or Alt or Win or LShift or LCtrl or LAlt;

    /// <summary>Left/right Ctrl, Shift, Alt, Win → the either-side code; any other key as it is.</summary>
    public static ushort Generic(ushort k) => k switch
    {
        LShift or RShift => Shift,
        LCtrl or RCtrl => Ctrl,
        LAlt or RAlt => Alt,
        RWin => Win,
        _ => k,
    };

    /// <summary>True when a key pressed on the keyboard matches this part of a shortcut.</summary>
    public static bool Matches(ushort part, ushort pressed) => part switch
    {
        Ctrl => pressed is Ctrl or LCtrl or RCtrl,
        Shift => pressed is Shift or LShift or RShift,
        Alt => pressed is Alt or LAlt or RAlt,
        Win => pressed is LWin or RWin,
        _ => part == pressed,
    };

    /// <summary>Letting this go after another key was hidden from Windows has an effect (Start menu, menu bar), so Dilo masks it.</summary>
    public static bool NeedsMask(ushort pressed) => pressed is LWin or RWin or Alt or LAlt or RAlt;

    /// <summary>Keys that type a character or move the text when pressed alone.</summary>
    public static bool Types(ushort k) =>
        k is >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A or >= 0x60 and <= 0x6F or >= 0xBA and <= 0xC0 or >= 0xDB and <= 0xDF
        || k is Space or Enter or Tab or Backspace or 0x2E /* Delete */ or 0xE2;

    public static string Name(ushort k) => k switch
    {
        Ctrl => "Ctrl", Shift => "Shift", Alt => "Alt", Win => "Win",
        LCtrl => "Left Ctrl", RCtrl => "Right Ctrl", LShift => "Left Shift", RShift => "Right Shift",
        LAlt => "Left Alt", RAlt => "Right Alt", RWin => "Right Win",
        MouseMiddle => "Middle click", MouseBack => "Mouse back button", MouseForward => "Mouse forward button",
        Space => "Space", Enter => "Enter", Tab => "Tab", Backspace => "Backspace", Escape => "Esc", CapsLock => "Caps Lock",
        0x13 => "Pause", 0x91 => "Scroll Lock", 0x90 => "Num Lock", 0x2C => "Print Screen",
        0x2D => "Insert", 0x2E => "Delete", 0x24 => "Home", 0x23 => "End", 0x21 => "Page Up", 0x22 => "Page Down",
        0x25 => "Left", 0x26 => "Up", 0x27 => "Right", 0x28 => "Down", 0x5D => "Menu",
        >= 0x30 and <= 0x39 => ((char)k).ToString(),
        >= 0x41 and <= 0x5A => ((char)k).ToString(),
        >= 0x60 and <= 0x69 => $"Num {k - 0x60}",
        0x6A => "Num *", 0x6B => "Num +", 0x6D => "Num -", 0x6E => "Num .", 0x6F => "Num /",
        >= F1 and <= 0x87 => $"F{k - F1 + 1}",
        0xBA => ";", 0xBB => "=", 0xBC => ",", 0xBD => "-", 0xBE => ".", 0xBF => "/", 0xC0 => "`",
        0xDB => "[", 0xDC => "\\", 0xDD => "]", 0xDE => "'",
        0xAD => "Mute", 0xAE => "Volume Down", 0xAF => "Volume Up", 0xB3 => "Play/Pause",
        _ => $"Key {k:X2}",
    };
}
