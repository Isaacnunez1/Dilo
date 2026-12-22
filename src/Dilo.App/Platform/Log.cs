using Dilo.Core.Storage;

namespace Dilo.App.Platform;

/// <summary>A small log on this PC (dilo.log beside the settings), for working out what went wrong. Never holds what was said.</summary>
internal static class Log
{
    private static readonly object Gate = new();

    /// <summary>With where in Dilo's code it happened (a few lines of it), so a report from a team mate can be traced.</summary>
    public static void Write(string where, Exception e)
    {
        var trace = string.Join(" < ", (e.StackTrace ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(l => l.Contains("Dilo.", StringComparison.Ordinal)).Take(6).Select(l => l.Length > 160 ? l[..160] : l));
        var inner = e.InnerException is { } i ? $" (from {i.GetType().Name}: {i.Message})" : "";
        Write(where, $"{e.GetType().Name}: {e.Message}{inner}{(trace.Length > 0 ? " | " + trace : "")}");
    }

    public static void Write(string where, string message)
    {
        try
        {
            lock (Gate)
            {
                var path = DiloPaths.Log;
                if (File.Exists(path) && new FileInfo(path).Length > 512 * 1024)
                    File.Move(path, path + ".old", overwrite: true);
                File.AppendAllText(path, $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss} [{where}] {message}{Environment.NewLine}");
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
