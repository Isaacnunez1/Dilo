using System.Text.Json;

namespace Dilo.Core.Storage;

/// <summary>One dictation: what was typed, where, and how long it took.</summary>
public sealed record Dictation(DateTimeOffset At, string Text, string? App, string Engine, double AudioSeconds, double TookSeconds);

/// <summary>The last <see cref="Max"/> dictations, kept on this PC only so one can be copied again.</summary>
public sealed class History
{
    public const int Max = 50;
    private readonly string _path;
    private readonly List<Dictation> _items;
    private readonly object _gate = new();

    public History(string? path = null)
    {
        _path = path ?? DiloPaths.History;
        _items = Read(_path);
    }

    /// <summary>Newest first.</summary>
    public IReadOnlyList<Dictation> Items { get { lock (_gate) return _items.ToList(); } }

    public event Action? Changed;

    public void Add(Dictation d)
    {
        lock (_gate)
        {
            _items.Insert(0, d);
            if (_items.Count > Max) _items.RemoveRange(Max, _items.Count - Max);
            Write();
        }
        Changed?.Invoke();
    }

    public void Clear()
    {
        lock (_gate) { _items.Clear(); Write(); }
        Changed?.Invoke();
    }

    private void Write()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var tmp = _path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(_items));
        File.Move(tmp, _path, overwrite: true);
    }

    private static List<Dictation> Read(string path)
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<List<Dictation>>(File.ReadAllText(path)) ?? [] : []; }
        catch (Exception e) when (e is JsonException or IOException) { return []; }
    }
}
