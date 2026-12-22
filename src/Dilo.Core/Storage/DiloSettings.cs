using System.Text.Json;
using System.Text.Json.Serialization;
using Dilo.Core.Ai;
using Dilo.Core.Input;
using Dilo.Core.Text;

namespace Dilo.Core.Storage;

/// <summary>The key, or keys, held down to talk.</summary>
public enum TalkKey
{
    /// <summary>Ctrl and the Windows key together (the default; nothing else in Windows uses them alone).</summary>
    CtrlWin,
    RightAlt,
    RightCtrl,
    F8,
    /// <summary>The person's own shortcut (<see cref="DiloSettings.CustomShortcut"/>).</summary>
    Custom,
}

/// <summary>Where Dilo's small pill shows on the screen.</summary>
public enum PillPlace { TopMiddle, TopRight, BottomMiddle }

/// <summary>One person's Dilo settings. Saved as JSON beside their engines and history.</summary>
public sealed class DiloSettings
{
    public TalkKey TalkKey { get; set; } = TalkKey.CtrlWin;
    /// <summary>The keys of the person's own shortcut (Windows key codes), used when <see cref="TalkKey"/> is Custom.</summary>
    public ushort[]? CustomShortcut { get; set; }
    /// <summary>The keys held to give a command (Windows key codes); null for Alt + Win. The dictation key only types.</summary>
    public ushort[]? CommandShortcutKeys { get; set; }
    /// <summary>The person's own command shortcut, kept so it stays on offer after they pick another.</summary>
    public ushort[]? CustomCommandShortcut { get; set; }
    /// <summary>The keys held to dictate straight to a chat in another app; null for Shift + Win.</summary>
    public ushort[]? SendShortcutKeys { get; set; }
    public ushort[]? CustomSendShortcut { get; set; }
    /// <summary>The send key is in use.</summary>
    public bool SendKey { get; set; } = true;
    /// <summary>The app (or the words in its window's title) that the send key writes to.</summary>
    public string SendTo { get; set; } = "Claude";
    /// <summary>The chat to open there first, by name; empty for whichever chat is open.</summary>
    public string SendChat { get; set; } = "";
    /// <summary>Presses Enter after writing, so the message is sent.</summary>
    public bool SendEnter { get; set; } = true;
    /// <summary>Goes back to the window the person was in.</summary>
    public bool SendReturn { get; set; } = true;
    /// <summary>Learns from words changed by hand after Dilo typed them.</summary>
    public bool LearnFromEdits { get; set; } = true;
    /// <summary>The engine in use; null until one is downloaded.</summary>
    public string? EngineId { get; set; }
    /// <summary>The microphone's name, or null for Windows' default.</summary>
    public string? Microphone { get; set; }
    /// <summary>Types a space after each dictation, so the next one doesn't stick to it.</summary>
    public bool SpaceAfter { get; set; } = true;
    /// <summary>Keeps the last dictations on this PC, to copy one again.</summary>
    public bool KeepHistory { get; set; } = true;
    /// <summary>Puts back whatever was on the clipboard after Dilo types.</summary>
    public bool RestoreClipboard { get; set; } = true;
    /// <summary>A short sound when listening starts and stops.</summary>
    public bool Sounds { get; set; } = true;
    public bool Paused { get; set; }
    /// <summary>The person's own words: names, brands, terms. Dilo spells these right even when they're misheard.</summary>
    public List<string> Words { get; set; } = ["Noctera", "Dilo"];
    /// <summary>The AI that cleans up each dictation, through the person's own sign-in.</summary>
    public AiChoice Ai { get; set; } = AiChoice.Off;
    /// <summary>Which Claude account: null is the one Claude Code is signed in to on this PC; otherwise one added in Dilo.</summary>
    public string? ClaudeAccount { get; set; }
    /// <summary>The Claude model for clean-up and rewrites (see AiModels).</summary>
    public string ClaudeModel { get; set; } = "haiku";
    /// <summary>Which ChatGPT account, the same way (through Codex).</summary>
    public string? ChatGptAccount { get; set; }
    /// <summary>Lets the AI see the app's name and the text just before the cursor, to fit the words to it.</summary>
    public bool AiSeesContext { get; set; } = true;
    /// <summary>Whether the transcript (recent dictations) is unfolded in the window. Folded at first, to save room.</summary>
    public bool TranscriptOpen { get; set; }
    /// <summary>Where the pill shows. Top middle by default, out of the way of chat boxes.</summary>
    public PillPlace PillPlace { get; set; } = PillPlace.TopMiddle;
    /// <summary>Spoken commands: "scratch that", "new line", "make it more formal"…</summary>
    public bool VoiceCommands { get; set; } = true;
    /// <summary>Listens all the time and acts on commands, with no key held. Only on when the person turns it on.</summary>
    public bool HandsFree { get; set; }
    /// <summary>What Dilo learned from the words the person changed: heard → use.</summary>
    public List<LearnedFix> Learned { get; set; } = [];
    /// <summary>Shows the words in the pill while the person talks.</summary>
    public bool LiveWords { get; set; } = true;
    /// <summary>After typing, shows the words for a few seconds, so one can be clicked and changed.</summary>
    public bool ReviewAfter { get; set; } = true;
    /// <summary>How long to wait for the AI before typing Dilo's own version.</summary>
    public double AiWaitSeconds { get; set; } = 3;
    public bool Welcomed { get; set; }

    /// <summary>A tip in the pill now and then, about something not tried yet.</summary>
    public bool Tips { get; set; } = true;
    /// <summary>The tips already shown (each is shown once), and the day of the last one (one a day at most).</summary>
    public List<string> TipsSeen { get; set; } = [];
    public string TipDay { get; set; } = "";

    /// <summary>Said once, when the window was first closed: Dilo is still running, by the clock.</summary>
    public bool ToldAboutTray { get; set; }

    /// <summary>The first sentence was typed and "Get started" was put away.</summary>
    public bool Started { get; set; }

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new LenientEnums() },
    };

    /// <summary>Dilo notices how this person works (where their windows go, which place they mean, what they say) and does it that way next time.</summary>
    public bool LearnHabits { get; set; } = true;

    /// <summary>Things written often, each under a few words to say ("my address").</summary>
    public List<Dilo.Core.Text.Snippet> Snippets { get; set; } = [];

    /// <summary>What it has noticed. Kept on this PC, listed in settings, removable one by one.</summary>
    public List<Dilo.Core.Text.Habit> Habits { get; set; } = [];

    /// <summary>While the command key is held, what can be clicked in the window in front gets a number to say.</summary>
    public bool NumbersOnHold { get; set; } = true;

    /// <summary>The person's own words for their browser accounts ("personal", "work"), by account (browser and profile folder).</summary>
    public Dictionary<string, string> AccountNames { get; set; } = [];

    /// <summary>The version whose "what's new" this person has been shown. Empty until Dilo has run once.</summary>
    public string SeenVersion { get; set; } = "";

    public static DiloSettings Load(string? path = null)
    {
        path ??= DiloPaths.Settings;
        try
        {
            if (File.Exists(path))
            {
                var loaded = JsonSerializer.Deserialize<DiloSettings>(File.ReadAllText(path), Json) ?? new();
                // A file edited by hand may hold "null" where a list belongs.
                loaded.Words ??= [];
                loaded.Learned ??= [];
                loaded.AccountNames ??= [];
                loaded.Habits ??= [];
                loaded.Snippets ??= [];
                loaded.TipsSeen ??= [];
                loaded.TipDay ??= "";
                loaded.Words.RemoveAll(w => string.IsNullOrWhiteSpace(w));
                loaded.Learned.RemoveAll(f => f is null);
                loaded.Habits.RemoveAll(h => h?.Key is null || h.Value is null || h.Kind is null);
                loaded.Snippets.RemoveAll(s => s?.Cue is null || s.Text is null);
                return loaded;
            }
        }
        catch (Exception e) when (e is JsonException or IOException or NotSupportedException)
        {
            // A damaged file starts fresh rather than stopping Dilo; the old one is kept beside it.
            try { File.Copy(path, path + ".broken", overwrite: true); } catch (IOException) { }
        }
        return new();
    }

    public void Save(string? path = null)
    {
        path ??= DiloPaths.Settings;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>The keys a preset stands for.</summary>
    public static Shortcut ShortcutOf(TalkKey key) => key switch
    {
        TalkKey.RightAlt => new Shortcut(Keys.RAlt),
        TalkKey.RightCtrl => new Shortcut(Keys.RCtrl),
        TalkKey.F8 => new Shortcut((ushort)(Keys.F1 + 7)),
        _ => new Shortcut(Keys.Ctrl, Keys.Win),
    };

    /// <summary>The shortcut in use. An own shortcut that's missing or can't work falls back to Ctrl + Win.</summary>
    [JsonIgnore]
    public Shortcut Shortcut =>
        TalkKey == TalkKey.Custom && CustomShortcut is { Length: > 0 } keys && new Shortcut(keys) is { Problem: null } own
            ? own
            : ShortcutOf(TalkKey == TalkKey.Custom ? TalkKey.CtrlWin : TalkKey);

    /// <summary>The command shortcuts on offer, the first one being the default.</summary>
    public static readonly IReadOnlyList<Shortcut> CommandPresets =
        [new Shortcut(Keys.Alt, Keys.Win), new Shortcut(Keys.Ctrl, Keys.Alt), new Shortcut(Keys.RCtrl), new Shortcut((ushort)(Keys.F1 + 8)), new Shortcut(Keys.MouseMiddle)];

    /// <summary>The command shortcut in use: never the same keys as the dictation shortcut.</summary>
    [JsonIgnore]
    public Shortcut CommandShortcut
    {
        get
        {
            var talk = Shortcut;
            var chosen = CommandShortcutKeys is { Length: > 0 } keys && new Shortcut(keys) is { Problem: null } own ? own : CommandPresets[0];
            return Clash(talk, chosen) is null ? chosen : CommandPresets.First(p => Clash(talk, p) is null);
        }
    }

    /// <summary>The send shortcuts on offer, the first one being the default.</summary>
    public static readonly IReadOnlyList<Shortcut> SendPresets =
        [new Shortcut(Keys.Shift, Keys.Win), new Shortcut(Keys.Ctrl, Keys.Shift, Keys.Win), new Shortcut(Keys.RAlt), new Shortcut((ushort)(Keys.F1 + 6)), new Shortcut(Keys.MouseMiddle)];

    /// <summary>The send shortcut in use: never the same keys as the other two.</summary>
    [JsonIgnore]
    public Shortcut SendShortcut
    {
        get
        {
            var (talk, command) = (Shortcut, CommandShortcut);
            bool Free(Shortcut s) => Clash(talk, s) is null && Clash(command, s) is null;
            var chosen = SendShortcutKeys is { Length: > 0 } keys && new Shortcut(keys) is { Problem: null } own ? own : SendPresets[0];
            return Free(chosen) ? chosen : SendPresets.First(Free);
        }
    }

    /// <summary>Why these two can't both be shortcuts of Dilo's; null when they can.</summary>
    public static string? Clash(Shortcut a, Shortcut b)
    {
        if (a.Equals(b)) return "That's the other key already. Each needs its own.";
        if (a.Main is { } main && b.Main == main) return $"Both would use {Keys.Name(main)}. Pick a different key for one of them.";
        return null;
    }

    /// <summary>"Ctrl + Win", for the tray menu and the window.</summary>
    [JsonIgnore]
    public string TalkKeyName => Shortcut.Name;

    public static string Describe(TalkKey key) => ShortcutOf(key).Name;
}
