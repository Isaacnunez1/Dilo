using System.Windows.Automation;
using System.Windows.Automation.Text;

namespace Dilo.App.Platform;

/// <summary>What the person is writing in: the window's title and the text just before the cursor.</summary>
internal sealed record WritingContext(string? Title, string? TextBefore, string? Selected = null, bool AtCursor = true, bool CanWrite = true, string? TextAfter = null, bool IsTextBox = true);

/// <summary>
/// Reads the text around the cursor through Windows' accessibility interface (UI Automation), the same way a
/// screen reader does, so the AI can fit the words to what's already written. Password boxes are never read,
/// and an app that's slow to answer is skipped.
/// </summary>
internal static class ContextReader
{
    public const int Keep = 4000;
    public const int MostSelected = 20000;

    /// <summary>Starts reading now, on its own thread; the result is null if it takes longer than <paramref name="limit"/>.</summary>
    public static Task<WritingContext?> ReadAsync(TimeSpan limit)
    {
        var title = Native.ForegroundTitle();
        var done = new TaskCompletionSource<WritingContext?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            string? before = null, selected = null, after = null;
            var atCursor = true;
            var canWrite = true;
            var isTextBox = true;
            try { canWrite = CanWriteHere(); isTextBox = IsTextBox(); (before, selected, atCursor, after) = Read(); }
            catch (Exception e) { Log.Write("context", e.GetType().Name + ": " + e.Message); }
            done.TrySetResult(new WritingContext(title, before, selected, atCursor, canWrite, after, isTextBox));
        }) { IsBackground = true, Name = "Dilo context" };
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
        return done.Task.WaitAsync(limit).ContinueWith(t => t.IsCompletedSuccessfully ? t.Result : new WritingContext(title, null));
    }

    /// <summary>The text before the cursor, the selected text if any, and the text after it. Some boxes only give their whole text (AtCursor is false).</summary>
    private static (string? Before, string? Selected, bool AtCursor, string? After) Read()
    {
        var focused = AutomationElement.FocusedElement;
        if (focused is null) return (null, null, true, null);
        if (focused.Current.IsPassword) return (null, null, true, null);

        if (focused.TryGetCurrentPattern(TextPattern.Pattern, out var tp) && tp is TextPattern text)
        {
            var selection = text.GetSelection();
            if (selection.Length > 0)
            {
                // Only the last stretch before the cursor: reading a long document from its start takes longer than the time allowed.
                string? s;
                try
                {
                    var before = selection[0].Clone();
                    before.MoveEndpointByRange(TextPatternRangeEndpoint.End, selection[0], TextPatternRangeEndpoint.Start);
                    before.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, -Keep);
                    s = before.GetText(Keep * 2);
                }
                catch (Exception e) when (e is InvalidOperationException or System.Runtime.InteropServices.COMException or ArgumentException or NotSupportedException)
                {
                    // An app that can't step back from the cursor: the whole text up to it, as before.
                    var whole = text.DocumentRange.Clone();
                    whole.MoveEndpointByRange(TextPatternRangeEndpoint.End, selection[0], TextPatternRangeEndpoint.Start);
                    s = whole.GetText(-1);
                }
                var chosen = selection[0].GetText(MostSelected + 1);
                // More than Dilo reads: never act on a part of it as if it were all of it.
                if (chosen.Length > MostSelected) chosen = null;
                string? rest = null;
                try
                {
                    var after = text.DocumentRange.Clone();
                    after.MoveEndpointByRange(TextPatternRangeEndpoint.Start, selection[0], TextPatternRangeEndpoint.End);
                    rest = after.GetText(Keep)?.Replace("\r\n", "\n").Replace('\r', '\n');
                }
                catch (Exception e) when (e is InvalidOperationException or System.Runtime.InteropServices.COMException or ArgumentException) { }
                return (Last(s), string.IsNullOrWhiteSpace(chosen) ? null : chosen.Replace("\r\n", "\n").Replace('\r', '\n'), true, rest);
            }
        }
        if (focused.TryGetCurrentPattern(ValuePattern.Pattern, out var vp) && vp is ValuePattern value)
            return (Last(value.Current.Value), null, false, null);
        return (null, null, true, null);
    }

    /// <summary>False only when what has focus is plainly not a place to write: a button, a link, a page that's just for reading.</summary>
    public static bool CanWriteHere()
    {
        var focused = AutomationElement.FocusedElement;
        if (focused is null) return false;
        var type = focused.Current.ControlType;
        if (type == ControlType.Edit || type == ControlType.ComboBox) return true;
        if (type == ControlType.Document)
            return !(focused.TryGetCurrentPattern(ValuePattern.Pattern, out var v) && ((ValuePattern)v).Current.IsReadOnly);
        return !(type == ControlType.Button || type == ControlType.Hyperlink || type == ControlType.ListItem || type == ControlType.List
            || type == ControlType.TabItem || type == ControlType.MenuItem || type == ControlType.CheckBox || type == ControlType.RadioButton
            || type == ControlType.TreeItem || type == ControlType.Image || type == ControlType.Window || type == ControlType.ToolBar);
    }

    /// <summary>True only when what has focus is plainly text to edit (for commands that would do damage anywhere else).</summary>
    public static bool IsTextBox()
    {
        var focused = AutomationElement.FocusedElement;
        if (focused is null) return false;
        var type = focused.Current.ControlType;
        if (type == ControlType.Edit || type == ControlType.ComboBox) return true;
        if (focused.TryGetCurrentPattern(ValuePattern.Pattern, out var v)) return !((ValuePattern)v).Current.IsReadOnly;
        return type == ControlType.Document && focused.TryGetCurrentPattern(TextPattern.Pattern, out _);
    }

    private static string? Last(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = s.Replace("\r\n", "\n").Replace('\r', '\n');
        return s.Length <= Keep ? s : s[^Keep..];
    }
}
