using System.Windows.Automation;
using System.Windows.Automation.Text;

namespace Dilo.App.Platform;

/// <summary>What the person is writing in: the window's title and the text just before the cursor.</summary>
internal sealed record WritingContext(string? Title, string? TextBefore, string? Selected = null, bool AtCursor = true);

/// <summary>
/// Reads the text around the cursor through Windows' accessibility interface (UI Automation), the same way a
/// screen reader does, so the AI can fit the words to what's already written. Password boxes are never read,
/// and an app that's slow to answer is skipped.
/// </summary>
internal static class ContextReader
{
    public const int Keep = 4000;

    /// <summary>Starts reading now, on its own thread; the result is null if it takes longer than <paramref name="limit"/>.</summary>
    public static Task<WritingContext?> ReadAsync(TimeSpan limit)
    {
        var title = Native.ForegroundTitle();
        var done = new TaskCompletionSource<WritingContext?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            string? before = null, selected = null;
            var atCursor = true;
            try { (before, selected, atCursor) = Read(); }
            catch (Exception e) { Log.Write("context", e.GetType().Name + ": " + e.Message); }
            done.TrySetResult(new WritingContext(title, before, selected, atCursor));
        }) { IsBackground = true, Name = "Dilo context" };
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
        return done.Task.WaitAsync(limit).ContinueWith(t => t.IsCompletedSuccessfully ? t.Result : new WritingContext(title, null));
    }

    /// <summary>The text before the cursor, and the selected text if any. Some boxes only give their whole text (AtCursor is false).</summary>
    private static (string? Before, string? Selected, bool AtCursor) Read()
    {
        var focused = AutomationElement.FocusedElement;
        if (focused is null) return (null, null, true);
        if (focused.Current.IsPassword) return (null, null, true);

        if (focused.TryGetCurrentPattern(TextPattern.Pattern, out var tp) && tp is TextPattern text)
        {
            var selection = text.GetSelection();
            if (selection.Length > 0)
            {
                var before = text.DocumentRange.Clone();
                before.MoveEndpointByRange(TextPatternRangeEndpoint.End, selection[0], TextPatternRangeEndpoint.Start);
                var s = before.GetText(-1);
                var chosen = selection[0].GetText(20000);
                return (Last(s), string.IsNullOrWhiteSpace(chosen) ? null : chosen, true);
            }
        }
        if (focused.TryGetCurrentPattern(ValuePattern.Pattern, out var vp) && vp is ValuePattern value)
            return (Last(value.Current.Value), null, false);
        return (null, null, true);
    }

    private static string? Last(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = s.Replace("\r\n", "\n").Replace('\r', '\n');
        return s.Length <= Keep ? s : s[^Keep..];
    }
}
