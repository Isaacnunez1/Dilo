using System.Text.Json;
using Dilo.Core.Ai;

namespace Dilo.Core.Storage;

/// <summary>One day's AI use for one AI and account: how many calls, and their tokens.</summary>
public sealed record UsageDay(string Day, string Ai, string? Account, int Calls, long Input, long Output, long Cached, double CostUsd)
{
    public long Total => Input + Output + Cached;
}

/// <summary>Totals over a stretch of days.</summary>
public sealed record UsageTotal(int Calls, long Input, long Output, long Cached, double CostUsd)
{
    public static readonly UsageTotal Zero = new(0, 0, 0, 0, 0);
    public long Total => Input + Output + Cached;
}

/// <summary>
/// The tokens Dilo's AI calls used, a day at a time, kept on this PC only (usage.json), so the person can
/// see what Dilo spends from their AI account. Kept for <see cref="KeepDays"/> days.
/// </summary>
public sealed class UsageLog
{
    public const int KeepDays = 400;
    private readonly string _path;
    private readonly List<UsageDay> _days;
    private readonly object _gate = new();

    public UsageLog(string? path = null)
    {
        _path = path ?? DiloPaths.Usage;
        _days = Read(_path);
    }

    public event Action? Changed;

    public IReadOnlyList<UsageDay> Days { get { lock (_gate) return _days.ToList(); } }

    public void Add(string ai, string? account, TokenCount count, DateTime? when = null)
    {
        var day = (when ?? DateTime.Now).ToString("yyyy-MM-dd");
        lock (_gate)
        {
            var i = _days.FindIndex(d => d.Day == day && d.Ai == ai && d.Account == account);
            var old = i >= 0 ? _days[i] : new UsageDay(day, ai, account, 0, 0, 0, 0, 0);
            var now = old with
            {
                Calls = old.Calls + 1, Input = old.Input + count.Input, Output = old.Output + count.Output,
                Cached = old.Cached + count.Cached, CostUsd = old.CostUsd + count.CostUsd,
            };
            if (i >= 0) _days[i] = now; else _days.Add(now);
            var oldest = (when ?? DateTime.Now).AddDays(-KeepDays).ToString("yyyy-MM-dd");
            _days.RemoveAll(d => string.CompareOrdinal(d.Day, oldest) < 0);
            try { Write(); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        Changed?.Invoke();
    }

    /// <summary>Everything from <paramref name="from"/> (a day) on, optionally for one AI only.</summary>
    public UsageTotal Since(DateTime from, string? ai = null)
    {
        var first = from.ToString("yyyy-MM-dd");
        lock (_gate)
        {
            var days = _days.Where(d => string.CompareOrdinal(d.Day, first) >= 0 && (ai is null || d.Ai == ai)).ToList();
            return new UsageTotal(days.Sum(d => d.Calls), days.Sum(d => d.Input), days.Sum(d => d.Output), days.Sum(d => d.Cached), days.Sum(d => d.CostUsd));
        }
    }

    public UsageTotal Today(DateTime? now = null) => Since((now ?? DateTime.Now).Date);

    /// <summary>Since Monday.</summary>
    public UsageTotal ThisWeek(DateTime? now = null)
    {
        var d = (now ?? DateTime.Now).Date;
        return Since(d.AddDays(-(((int)d.DayOfWeek + 6) % 7)));
    }

    public UsageTotal ThisMonth(DateTime? now = null)
    {
        var d = (now ?? DateTime.Now).Date;
        return Since(new DateTime(d.Year, d.Month, 1));
    }

    public void Clear()
    {
        lock (_gate)
        {
            _days.Clear();
            try { Write(); } catch (IOException) { }
        }
        Changed?.Invoke();
    }

    /// <summary>A token count people can read: 950, 12.4k, 3.1M.</summary>
    public static string Short(long n) => n switch
    {
        < 1000 => n.ToString(),
        < 1_000_000 => (n / 1000.0).ToString(n < 10_000 ? "0.0" : "0", System.Globalization.CultureInfo.InvariantCulture) + "k",
        _ => (n / 1_000_000.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "M",
    };

    /// <summary>What it comes to in dollars at API prices; null when the AI doesn't say (ChatGPT).</summary>
    public static string? Dollars(UsageTotal t) => t.CostUsd <= 0 ? (t.Calls == 0 ? "$0.00" : null)
        : t.CostUsd < 0.01 ? "under $0.01"
        : "$" + t.CostUsd.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

    private void Write()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_days));
            File.Move(tmp, _path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // kept in memory; written with the next call
    }

    private static List<UsageDay> Read(string path)
    {
        try { return File.Exists(path) ? (JsonSerializer.Deserialize<List<UsageDay>>(File.ReadAllText(path)) ?? []).Where(d => d?.Day is not null && d.Ai is not null).ToList() : []; }
        catch (IOException) { return []; }
        catch (JsonException)
        {
            try { File.Copy(path, path + ".broken", overwrite: true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            return [];
        }
    }
}
