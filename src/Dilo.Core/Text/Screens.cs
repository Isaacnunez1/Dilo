namespace Dilo.Core.Text;

/// <summary>A monitor: its number in Windows' display settings, its whole area and the part windows may use, and whether it's the main one.</summary>
public sealed record ScreenArea(int Number, int X, int Y, int Width, int Height, int WorkX, int WorkY, int WorkWidth, int WorkHeight, bool Main)
{
    public double MidX => X + Width / 2.0;
    public double MidY => Y + Height / 2.0;
}

/// <summary>Which monitor "the other one", "the left one" or "monitor two" is, and where a window lands when it's moved there.</summary>
public static class Screens
{
    /// <summary>The screen meant, seen from the one the window is on. Null when there's no such screen (or only one).</summary>
    /// <param name="where">"other", "left", "right", "up", "down", "main", or a number.</param>
    public static ScreenArea? Pick(IReadOnlyList<ScreenArea> screens, ScreenArea from, string where)
    {
        var others = screens.Where(s => s != from).ToList();
        if (others.Count == 0) return null;
        // Left to right, then top to bottom: the order people see them in.
        var inOrder = screens.OrderBy(s => s.X).ThenBy(s => s.Y).ToList();
        switch (where)
        {
            case "other" or "next":
                return inOrder[(inOrder.IndexOf(from) + 1) % inOrder.Count];
            case "main":
                return screens.FirstOrDefault(s => s.Main) is { } main && main != from ? main : null;
            case "left": return others.Where(s => s.MidX < from.MidX - 1).OrderByDescending(s => s.MidX).ThenBy(s => Math.Abs(s.MidY - from.MidY)).FirstOrDefault();
            case "right": return others.Where(s => s.MidX > from.MidX + 1).OrderBy(s => s.MidX).ThenBy(s => Math.Abs(s.MidY - from.MidY)).FirstOrDefault();
            case "up": return others.Where(s => s.MidY < from.MidY - 1).OrderByDescending(s => s.MidY).ThenBy(s => Math.Abs(s.MidX - from.MidX)).FirstOrDefault();
            case "down": return others.Where(s => s.MidY > from.MidY + 1).OrderBy(s => s.MidY).ThenBy(s => Math.Abs(s.MidX - from.MidX)).FirstOrDefault();
        }
        if (!int.TryParse(where, out var number)) return null;
        // With two screens, "the second one" is the one the window isn't on, whatever Windows numbered them.
        var byNumber = screens.FirstOrDefault(s => s.Number == number) ?? (number >= 1 && number <= inOrder.Count ? inOrder[number - 1] : null);
        return byNumber == from ? null : byNumber;
    }

    /// <summary>
    /// Where the window goes on the other screen: the same place and share of the screen it had on this one, and
    /// never bigger than the screen or hanging off its edge.
    /// </summary>
    public static (int X, int Y, int Width, int Height) Place((int X, int Y, int Width, int Height) window, ScreenArea from, ScreenArea to)
    {
        double sx = (double)to.WorkWidth / Math.Max(1, from.WorkWidth), sy = (double)to.WorkHeight / Math.Max(1, from.WorkHeight);
        var w = (int)Math.Clamp(Math.Round(window.Width * sx), Math.Min(320, to.WorkWidth), to.WorkWidth);
        var h = (int)Math.Clamp(Math.Round(window.Height * sy), Math.Min(200, to.WorkHeight), to.WorkHeight);
        var x = to.WorkX + (int)Math.Round((window.X - from.WorkX) * sx);
        var y = to.WorkY + (int)Math.Round((window.Y - from.WorkY) * sy);
        x = Math.Clamp(x, to.WorkX, to.WorkX + to.WorkWidth - w);
        y = Math.Clamp(y, to.WorkY, to.WorkY + to.WorkHeight - h);
        return (x, y, w, h);
    }
}
