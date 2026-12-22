using Dilo.Core.Text;

namespace Dilo.Core.Tests;

public sealed class AreasTests
{
    /// <summary>A window like a chat app: a toolbar, a sidebar of 40 chats, and 90 links in three columns.</summary>
    private static List<Box> Window()
    {
        var boxes = new List<Box>();
        for (var i = 0; i < 12; i++) boxes.Add(new Box(10 + i * 70, 10, 60, 24));
        for (var i = 0; i < 40; i++) boxes.Add(new Box(10, 60 + i * 14, 150, 13));
        for (var i = 0; i < 90; i++) boxes.Add(new Box(220 + i % 3 * 250, 60 + i / 3 * 14, 200, 13));
        return boxes;
    }

    [Fact]
    public void A_crowded_window_becomes_a_few_areas()
    {
        var boxes = Window();
        var areas = Areas.Split(boxes, 30);
        Assert.InRange(areas.Count, 5, 10);
        Assert.All(areas, a => Assert.InRange(a.Count, 4, 30));
        Assert.Equal(Enumerable.Range(0, boxes.Count), areas.SelectMany(a => a).Order());
        // Along the natural gaps: the toolbar is one area, and the sidebar isn't mixed with the page.
        Assert.Equal(Enumerable.Range(0, 12), areas[0].Order());
        Assert.All(areas, a => Assert.True(a.All(i => i is >= 12 and < 52) || a.All(i => i is < 12 or >= 52)));
        // Areas don't run into each other.
        var around = areas.Select(a => Box.Around(a.Select(i => boxes[i]))).ToList();
        for (var i = 0; i < around.Count; i++)
            for (var j = i + 1; j < around.Count; j++) Assert.False(around[i].Touches(around[j]), $"{i} and {j}");
    }

    [Fact]
    public void A_quiet_window_stays_whole() => Assert.Single(Areas.Split(Window().Take(25).ToList(), 30));

    [Fact]
    public void A_wrapper_and_what_it_wraps_get_one_number()
    {
        var kept = Areas.Distinct(
        [
            (new Box(0, 0, 200, 30), new Named("", "item")),           // 0: a nameless row…
            (new Box(4, 2, 190, 26), new Named("Dilo app", "link")),   // 1: …around its link
            (new Box(0, 40, 200, 30), new Named("Ana, 2 unread", "item")), // 2: a named row…
            (new Box(4, 42, 190, 26), new Named("Ana", "link")),       // 3: …says more than its link
            (new Box(0, 80, 200, 30), new Named("Budget", "tab")),     // 4: a tab…
            (new Box(180, 86, 16, 16), new Named("Close", "button")),  // 5: …and its small close button are two things
            (new Box(0, 120, 300, 40), new Named("", "item")),         // 6: a nameless bar…
            (new Box(4, 124, 60, 30), new Named("Bold", "button")), (new Box(70, 124, 60, 30), new Named("Italic", "button")), // 7, 8: …of buttons
        ]);
        Assert.Equal([1, 2, 4, 5, 7, 8], kept);
    }
}
