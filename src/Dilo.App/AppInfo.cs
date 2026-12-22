using System.Reflection;

namespace Dilo.App;

/// <summary>Which build is running.</summary>
public static class AppInfo
{
    public static string FullVersion { get; } =
        typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";

    /// <summary>This build's version number, e.g. 0.1.6.</summary>
    public static Version Version { get; } = typeof(AppInfo).Assembly.GetName().Version is { } v
        ? new Version(v.Major, v.Minor, Math.Max(v.Build, 0)) : new Version(0, 0, 0);

    public static string VersionText => $"Version {Version}";

    public static string WhatsNew { get; } = Read("Dilo.App.WhatsNew.txt");

    /// <summary>What this update brings, a line each: the first block of WhatsNew.txt, up to its first empty line.</summary>
    public static IReadOnlyList<string> Latest { get; } = WhatsNew.ReplaceLineEndings("\n").Split("\n\n")[0]
        .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static string Read(string name)
    {
        using var s = typeof(AppInfo).Assembly.GetManifestResourceStream(name);
        return s is null ? "" : new StreamReader(s).ReadToEnd().Trim();
    }

    /// <summary>Where the installer put Dilo's own files (the voice detector sits beside Dilo.exe).</summary>
    public static string SileroPath => Path.Combine(AppContext.BaseDirectory, "silero_vad.onnx");
}
