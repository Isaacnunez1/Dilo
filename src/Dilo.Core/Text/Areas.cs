namespace Dilo.Core.Text;

/// <summary>A rectangle on the screen, in pixels.</summary>
public readonly record struct Box(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;
    public double Bottom => Y + Height;
    public double Area => Width * Height;

    public bool Contains(Box o, double slack = 2) => o.X >= X - slack && o.Y >= Y - slack && o.Right <= Right + slack && o.Bottom <= Bottom + slack;
    public bool Touches(Box o) => o.X < Right && X < o.Right && o.Y < Bottom && Y < o.Bottom;

    public static Box Around(IEnumerable<Box> boxes)
    {
        double x = double.MaxValue, y = double.MaxValue, r = double.MinValue, b = double.MinValue;
        foreach (var o in boxes) { x = Math.Min(x, o.X); y = Math.Min(y, o.Y); r = Math.Max(r, o.Right); b = Math.Max(b, o.Bottom); }
        return r < x ? default : new Box(x, y, r - x, b - y);
    }
}

/// <summary>
/// Keeps "show numbers" readable. A screen with a hundred clickable things isn't numbered all at once: it's split
/// into a few areas along its natural gaps (a toolbar, a sidebar, the page), and one area at a time is numbered.
/// </summary>
public static class Areas
{
    /// <summary>The things worth a number of their own: not a wrapper and what it wraps, both.</summary>
    public static List<int> Distinct(IReadOnlyList<(Box Box, Named Named)> things)
    {
        var drop = new HashSet<int>();
        for (var i = 0; i < things.Count; i++)
        {
            var (outer, name) = things[i];
            var inside = 0;
            for (var j = 0; j < things.Count; j++)
            {
                if (j == i || drop.Contains(j) || !outer.Contains(things[j].Box) || things[j].Box.Contains(outer, 0) && j < i) continue;
                inside++;
                var inner = things[j];
                if (inner.Box.Area < outer.Area * 0.5) continue;
                // Nearly the same spot: one number. The one with the fuller name stays.
                if (name.Name.Length == 0 || string.Equals(name.Name, inner.Named.Name, StringComparison.OrdinalIgnoreCase)) drop.Add(i);
                else if (inner.Named.Name.Length == 0 || name.Name.Contains(inner.Named.Name, StringComparison.OrdinalIgnoreCase)) drop.Add(j);
            }
            // A nameless box around several things is only a wrapper.
            if (inside >= 2 && name.Name.Length == 0 && name.Kind == "item") drop.Add(i);
        }
        return Enumerable.Range(0, things.Count).Where(i => !drop.Contains(i)).ToList();
    }

    /// <summary>Groups of at most <paramref name="most"/> things that sit together, in reading order.</summary>
    public static List<List<int>> Split(IReadOnlyList<Box> boxes, int most)
    {
        var result = new List<List<int>>();
        Split(Enumerable.Range(0, boxes.Count).ToList(), boxes, Math.Max(1, most), result);
        return result.OrderBy(g => Math.Round(Box.Around(g.Select(i => boxes[i])).Y / 60)).ThenBy(g => Box.Around(g.Select(i => boxes[i])).X).ToList();
    }

    private static void Split(List<int> items, IReadOnlyList<Box> boxes, int most, List<List<int>> result)
    {
        if (items.Count <= most) { result.Add(items); return; }
        var n = items.Count;
        var least = Math.Max(4, n / 20); // no crumbs
        (List<int> Sorted, int At, double Gap)? best = null;
        foreach (var across in new[] { false, true })
        {
            double Start(int i) => across ? boxes[i].X : boxes[i].Y;
            double End(int i) => across ? boxes[i].Right : boxes[i].Bottom;
            var sorted = items.OrderBy(Start).ToList();
            var end = double.MinValue;
            for (var i = 0; i < n - 1; i++)
            {
                end = Math.Max(end, End(sorted[i]));
                if (i + 1 < least || n - i - 1 < least) continue;
                // The widest empty strip that runs all the way through.
                var gap = Start(sorted[i + 1]) - end;
                if (gap >= 4 && (best is null || gap > best.Value.Gap + 1 || gap >= best.Value.Gap - 1 && Math.Abs(i + 1 - n / 2) < Math.Abs(best.Value.At - n / 2))) best = (sorted, i + 1, gap);
            }
        }
        if (best is null)
        {
            // No clear gap (a long list): cut it in half along its length.
            var around = Box.Around(items.Select(i => boxes[i]));
            var across = around.Width > around.Height * 1.5;
            var sorted = items.OrderBy(i => across ? boxes[i].X + boxes[i].Width / 2 : boxes[i].Y + boxes[i].Height / 2)
                .ThenBy(i => across ? boxes[i].Y : boxes[i].X).ToList();
            best = (sorted, n / 2, 0);
        }
        Split(best.Value.Sorted.Take(best.Value.At).ToList(), boxes, most, result);
        Split(best.Value.Sorted.Skip(best.Value.At).ToList(), boxes, most, result);
    }
}
