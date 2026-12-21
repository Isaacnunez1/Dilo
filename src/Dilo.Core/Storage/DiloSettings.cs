using System.Text.Json;
using System.Text.Json.Serialization;

namespace Dilo.Core.Storage;

/// <summary>The key, or keys, held down to talk.</summary>
public enum TalkKey
{
    /// <summary>Ctrl and the Windows key together (the default; nothing else in Windows uses them alone).</summary>
    CtrlWin,
    RightAlt,
    RightCtrl,
    F8,
}

/// <summary>One person's Dilo settings. Saved as JSON beside their engines and history.</summary>
public sealed class DiloSettings
{
    public TalkKey TalkKey { get; set; } = TalkKey.CtrlWin;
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
            if (File.Exists(path)) return JsonSerializer.Deserialize<DiloSettings>(File.ReadAllText(path), Json) ?? new();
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

    /// <summary>"Ctrl + Win", for the tray menu and the pill.</summary>
    public static string Describe(TalkKey key) => key switch
    {
        TalkKey.CtrlWin => "Ctrl + Win",
        TalkKey.RightAlt => "Right Alt",
        TalkKey.RightCtrl => "Right Ctrl",
        TalkKey.F8 => "F8",
        _ => key.ToString(),
    };
}
