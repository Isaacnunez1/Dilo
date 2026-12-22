using System.Text.Json;

namespace Dilo.Core.Storage;

/// <summary>
/// One dictation: what was typed, where, and how long it took. <see cref="Heard"/> is what the voice engine
/// heard, when Dilo or the AI changed it; <see cref="FixedBy"/> says who did. Archived ones are kept out of the
/// way, folded under Archive.
/// </summary>
public sealed record Dictation(DateTimeOffset At, string Text, string? App, string Engine, double AudioSeconds, double TookSeconds,
    string? Heard = null, string? FixedBy = null, bool Archived = false, string? Id = null)
{
    /// <summary>Older history files have no ids; the time stands in for one.</summary>
    public string Key => Id ?? At.ToUnixTimeMilliseconds().ToString();
}

/// <summary>
/// Dictations kept on this PC only, so one can be copied again: the last <see cref="Max"/> in the list,
/// and up to <see cref="MaxArchived"/> archived ones.
/// </summary>
public sealed class History
{
    public const int Max = 100;
    public const int MaxArchived = 1000;
    private readonly string _path;
    private readonly List<Dictation> _items;
    private readonly object _gate = new();

    public History(string? path = null)
    {
        _path = path ?? DiloPaths.History;
        _items = Read(_path);
    }

    /// <summary>Newest first.</summary>
    public IReadOnlyList<Dictation> Items { get { lock (_gate) return _items.Where(d => !d.Archived).ToList(); } }

    /// <summary>Archived dictations, newest first.</summary>
    public IReadOnlyList<Dictation> Archived { get { lock (_gate) return _items.Where(d => d.Archived).ToList(); } }

    public event Action? Changed;

    public void Add(Dictation d)
    {
        lock (_gate)
        {
            _items.Insert(0, d with { Id = d.Id ?? Guid.NewGuid().ToString("N") });
            Trim();
            Write();
        }
        Changed?.Invoke();
    }

    /// <summary>Moves a dictation into the archive, or back out of it.</summary>
    public void Archive(string key, bool archived = true) => Change(key, d => d with { Archived = archived });

    public void Delete(string key) => Change(key, _ => null);

    /// <summary>Puts in the text as changed after typing (a word swapped from the pill).</summary>
    public void SetText(string key, string text) => Change(key, d => d with { Text = text });

    /// <summary>Archives every dictation in the list.</summary>
    public void ArchiveAll()
    {
        lock (_gate)
        {
            for (var i = 0; i < _items.Count; i++) _items[i] = _items[i] with { Archived = true };
            Trim();
            Write();
        }
        Changed?.Invoke();
    }

    /// <summary>Deletes the dictations in the list, or the archived ones.</summary>
    public void Clear(bool archived = false)
    {
        lock (_gate) { _items.RemoveAll(d => d.Archived == archived); Write(); }
        Changed?.Invoke();
    }

    /// <summary>The dictations as plain text, oldest first, to save in a file of the person's choosing.</summary>
    public static string ToText(IEnumerable<Dictation> items) =>
        string.Join(Environment.NewLine + Environment.NewLine, items.OrderBy(d => d.At).Select(d =>
            $"{d.At.ToLocalTime():yyyy-MM-dd HH:mm}{(d.App is null ? "" : " · " + d.App)}{Environment.NewLine}{d.Text}"))
        + Environment.NewLine;

    private void Change(string key, Func<Dictation, Dictation?> change)
    {
        lock (_gate)
        {
            var i = _items.FindIndex(d => d.Key == key);
            if (i < 0) return;
            if (change(_items[i]) is { } d) _items[i] = d;
            else _items.RemoveAt(i);
            Trim();
            Write();
        }
        Changed?.Invoke();
    }

    private void Trim()
    {
        // Past the list's length, the oldest move to the archive rather than vanish.
        var live = 0;
        for (var i = 0; i < _items.Count; i++)
            if (!_items[i].Archived && ++live > Max) _items[i] = _items[i] with { Archived = true };
        var archived = 0;
        _items.RemoveAll(d => d.Archived && ++archived > MaxArchived);
    }

    private void Write()
    {
        // A file that's briefly locked (a backup, a virus scanner) mustn't stop a dictation: the list is kept in
        // memory and written again with the next change.
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_items));
            File.Move(tmp, _path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static List<Dictation> Read(string path)
    {
        try { return File.Exists(path) ? (JsonSerializer.Deserialize<List<Dictation>>(File.ReadAllText(path)) ?? []).Where(d => d?.Text is not null).ToList() : []; }
        catch (IOException) { return []; }
        catch (JsonException)
        {
            // A damaged file is kept beside the new one rather than written over.
            try { File.Copy(path, path + ".broken", overwrite: true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            return [];
        }
    }
}
