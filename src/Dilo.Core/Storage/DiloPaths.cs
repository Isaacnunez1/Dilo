namespace Dilo.Core.Storage;

/// <summary>Where Dilo keeps each person's own things, on their PC only: %LOCALAPPDATA%\Noctera\Dilo.</summary>
public static class DiloPaths
{
    private static string? _root;

    /// <summary>The data folder. Tests and CI checks point it elsewhere with DILO_HOME.</summary>
    public static string Root
    {
        get
        {
            if (_root is not null) return _root;
            var env = Environment.GetEnvironmentVariable("DILO_HOME");
            _root = !string.IsNullOrWhiteSpace(env) ? env
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Noctera", "Dilo");
            Directory.CreateDirectory(_root);
            return _root;
        }
        set => _root = value;
    }

    public static string Settings => Path.Combine(Root, "settings.json");
    public static string History => Path.Combine(Root, "history.json");
    public static string Engines => Path.Combine(Root, "engines");
    public static string Log => Path.Combine(Root, "dilo.log");
    public static string Usage => Path.Combine(Root, "usage.json");
    public static string Tally => Path.Combine(Root, "tally.json");
    public static string EngineFolder(string id) => Path.Combine(Engines, id);
}
