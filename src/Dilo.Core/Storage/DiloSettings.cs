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

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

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

    /// <summary>"Ctrl + Win", for the tray menu and the window.</summary>
    [JsonIgnore]
    public string TalkKeyName => Shortcut.Name;

    public static string Describe(TalkKey key) => ShortcutOf(key).Name;
}
