using Dilo.Core.Storage;

namespace Dilo.App.Platform;

/// <summary>A small log on this PC (dilo.log beside the settings), for working out what went wrong. Never holds what was said.</summary>
internal static class Log
{
    private static readonly object Gate = new();

    public static void Write(string where, Exception e) => Write(where, $"{e.GetType().Name}: {e.Message}");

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
