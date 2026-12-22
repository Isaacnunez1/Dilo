using System.Text.Json;

namespace Dilo.Core.Storage;

/// <summary>One day's use of Dilo, in numbers only: never what was said.</summary>
public sealed record TallyDay(string Day, int Words, double Seconds, int Dictations, int Commands, int Fixes);

/// <summary>What the person sees of it: this week, and since they started.</summary>
/// <param name="MinutesSaved">Against typing the same words at a usual 40 words a minute.</param>
/// <param name="Streak">Days in a row with Dilo, counting today (or up to yesterday, if today hasn't started).</param>
public sealed record TallySummary(int WeekWords, int WeekMinutesSaved, int WeekCommands, int Streak, int AllWords, int AllMinutesSaved, int WordsAMinute)
{
    public bool Any => AllWords > 0 || WeekCommands > 0;
}

/// <summary>
/// How much Dilo was used, a day at a time, kept on this PC only (tally.json): words written by voice, seconds of
/// talking, commands carried out, words it fixed. It's what "Your week" in the window is counted from.
/// </summary>
public sealed class Tally
{
    public const int KeepDays = 800;
    /// <summary>What typing by hand manages, for "time saved".</summary>
    public const double TypingWordsAMinute = 40;
    private readonly string _path;
    private readonly List<TallyDay> _days;
    private readonly object _gate = new();

    public Tally(string? path = null)
    {
        _path = path ?? DiloPaths.Tally;
        _days = Read(_path);
    }

    public event Action? Changed;

    public void AddDictation(int words, double seconds, int fixes = 0, DateTime? when = null) =>
        Add(d => d with { Words = d.Words + Math.Max(0, words), Seconds = d.Seconds + Math.Max(0, seconds), Dictations = d.Dictations + 1, Fixes = d.Fixes + Math.Max(0, fixes) }, when);

    public void AddCommand(DateTime? when = null) => Add(d => d with { Commands = d.Commands + 1 }, when);

    private void Add(Func<TallyDay, TallyDay> change, DateTime? when)
    {
        var at = when ?? DateTime.Now;
        var day = at.ToString("yyyy-MM-dd");
        lock (_gate)
        {
            var i = _days.FindIndex(d => d.Day == day);
            var now = change(i >= 0 ? _days[i] : new TallyDay(day, 0, 0, 0, 0, 0));
            if (i >= 0) _days[i] = now; else _days.Add(now);
            var oldest = at.AddDays(-KeepDays).ToString("yyyy-MM-dd");
            _days.RemoveAll(d => string.CompareOrdinal(d.Day, oldest) < 0);
            Write();
        }
        Changed?.Invoke();
    }

    /// <summary>How many dictations and commands, ever.</summary>
    public (int Dictations, int Commands) Counts()
    {
        lock (_gate) return (_days.Sum(d => d.Dictations), _days.Sum(d => d.Commands));
    }

    public TallySummary Summary(DateTime? now = null)
    {
        var today = (now ?? DateTime.Now).Date;
        List<TallyDay> days;
        lock (_gate) days = _days.ToList();
        var from = today.AddDays(-6).ToString("yyyy-MM-dd");
        var week = days.Where(d => string.CompareOrdinal(d.Day, from) >= 0 && string.CompareOrdinal(d.Day, today.ToString("yyyy-MM-dd")) <= 0).ToList();
        var used = days.Where(d => d.Dictations + d.Commands > 0).Select(d => d.Day).ToHashSet();
        // Today not started yet doesn't break a streak: it's counted up to yesterday.
        var at = used.Contains(today.ToString("yyyy-MM-dd")) ? today : today.AddDays(-1);
        var streak = 0;
        while (used.Contains(at.ToString("yyyy-MM-dd"))) { streak++; at = at.AddDays(-1); }
        var allWords = days.Sum(d => d.Words);
        var allSeconds = days.Sum(d => d.Seconds);
        return new TallySummary(week.Sum(d => d.Words), Saved(week.Sum(d => d.Words), week.Sum(d => d.Seconds)), week.Sum(d => d.Commands), streak,
            allWords, Saved(allWords, allSeconds), allSeconds >= 20 ? (int)Math.Round(allWords / (allSeconds / 60)) : 0);
    }

    private static int Saved(int words, double seconds) => (int)Math.Max(0, Math.Round(words / TypingWordsAMinute - seconds / 60));

    /// <summary>"1 h 12 min", "8 min".</summary>
    public static string Minutes(int minutes) => minutes >= 60 ? $"{minutes / 60} h {minutes % 60} min" : $"{minutes} min";

    private void Write()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_days));
            File.Move(tmp, _path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // kept in memory; written with the next one
    }

    private static List<TallyDay> Read(string path)
    {
        try { return File.Exists(path) ? (JsonSerializer.Deserialize<List<TallyDay>>(File.ReadAllText(path)) ?? []).Where(d => d?.Day is { Length: 10 }).ToList() : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return []; }
    }
}
