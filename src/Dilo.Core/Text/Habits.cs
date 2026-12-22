namespace Dilo.Core.Text;

/// <summary>
/// Something Dilo noticed about how this person works, kept on this PC only: what they mean by a phrase Dilo didn't
/// get, which of several places they mean by a name, where they put an app's windows.
/// </summary>
/// <param name="Kind">"phrase", "place" or "screen".</param>
/// <param name="Key">What it's about: the phrase as said, the name asked for, the app.</param>
/// <param name="Value">What was learned: the command that worked, the place they chose, the screen.</param>
/// <param name="Times">How often it was seen. A habit is only acted on once it has been seen more than once.</param>
public sealed record Habit(string Kind, string Key, string Value, int Times = 1);

public static class Habits
{
    public const string Phrase = "phrase", Place = "place", Screen = "screen";

    /// <summary>How often something must be seen before Dilo does it by itself.</summary>
    public const int Enough = 2;
    private const int Most = 300, Sure = 6;

    public static string Norm(string s) =>
        string.Join(' ', new string(s.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) || c == '\'' ? c : ' ').ToArray()).Split(' ', StringSplitOptions.RemoveEmptyEntries));

    /// <summary>
    /// Seen once more. The same again makes the habit surer; something else makes it less sure, and replaces it once
    /// it's no longer sure at all: one slip doesn't undo a habit, and a real change of habit takes over in a few goes.
    /// True when this is what made it a habit (worth telling the person, once).
    /// </summary>
    public static bool See(List<Habit> habits, string kind, string key, string value, int weight = 1)
    {
        key = Norm(key);
        if (key.Length == 0 || value.Length == 0) return false;
        var at = habits.FindIndex(h => h.Kind == kind && h.Key == key);
        if (at < 0)
        {
            habits.Insert(0, new Habit(kind, key, value, Math.Min(weight, Sure)));
            if (habits.Count > Most) habits.RemoveRange(Most, habits.Count - Most);
            return weight >= Enough;
        }
        var had = habits[at];
        habits.RemoveAt(at);
        if (had.Value == value)
        {
            habits.Insert(0, had with { Times = Math.Min(had.Times + weight, Sure) });
            return had.Times < Enough && had.Times + weight >= Enough;
        }
        var left = had.Times - weight;
        // Done the other way: the old habit fades, and the new way starts once it's gone.
        if (left > 0) { habits.Insert(0, had with { Times = left }); return false; }
        habits.Insert(0, new Habit(kind, key, value, Math.Max(1, -left)));
        return false;
    }

    /// <summary>What Dilo may do by itself: the habit for this, if it has been seen often enough.</summary>
    public static string? For(IReadOnlyList<Habit> habits, string kind, string key)
    {
        key = Norm(key);
        return habits.FirstOrDefault(h => h.Kind == kind && h.Key == key && h.Times >= Enough)?.Value;
    }

    /// <summary>In plain words, for the list in settings.</summary>
    public static string Describe(Habit h) => h.Kind switch
    {
        Phrase => $"“{h.Key}” means “{h.Value}”",
        Screen => $"{Capital(h.Key)} windows go to screen {h.Value.Split('|')[0]}{(h.Value.EndsWith("|max", StringComparison.Ordinal) ? ", full size" : "")}",
        Place => h.Value == "app" ? $"“{Capital(h.Key)}” is the app, not the browser tab"
            : h.Value.Split(':') is [_, var whose] && whose.Length > 0 ? $"“{Capital(h.Key)}” is the browser tab in your {whose} account" : $"“{Capital(h.Key)}” is the browser tab, not the app",
        _ => h.Key,
    };

    private static string Capital(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
}
