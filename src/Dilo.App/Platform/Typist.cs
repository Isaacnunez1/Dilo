using System.Windows;
using static Dilo.App.Platform.Native;

namespace Dilo.App.Platform;

/// <summary>
/// Types text where the person is writing: puts it on the clipboard, presses Ctrl + V, then puts back whatever
/// was on the clipboard before. Dilo's text is marked so it stays out of Windows' clipboard history (Win + V).
/// </summary>
internal static class Typist
{
    public enum Outcome { Typed, CopiedOnly }

    /// <param name="canType">False when Windows won't let Dilo type there (an app running as administrator):
    /// the text is then left on the clipboard, for the person to paste.</param>
    public static async Task<Outcome> TypeAsync(string text, bool restoreClipboard, bool canType)
    {
        var saved = restoreClipboard && canType ? Snapshot() : null;
        if (!await SetTextAsync(text, keepOutOfHistory: canType)) throw new InvalidOperationException("The clipboard was busy. Try again.");
        if (!canType) return Outcome.CopiedOnly;

        var ours = GetClipboardSequenceNumber();
        await WaitForKeysUpAsync();
        Send(Key(VK_CONTROL, false), Key(VK_V, false), Key(VK_V, true), Key(VK_CONTROL, true));

        if (saved is not null)
        {
            // Give the app time to read the clipboard before it's put back.
            await Task.Delay(450);
            if (GetClipboardSequenceNumber() == ours) Restore(saved);
        }
        return Outcome.Typed;
    }

    /// <summary>
    /// Selects the last <paramref name="chars"/> characters before the cursor (Shift + Left), so the next
    /// <see cref="TypeAsync"/> replaces them. Used to change a word in a dictation that was just typed.
    /// </summary>
    public static async Task SelectBackAsync(int chars)
    {
        await WaitForKeysUpAsync();
        const ushort Left = 0x25;
        var inputs = new List<INPUT> { Key(VK_LSHIFT, false) };
        for (var i = 0; i < chars; i++)
        {
            var down = Key(Left, false);
            down.u.ki.dwFlags |= KEYEVENTF_EXTENDEDKEY;
            var up = Key(Left, true);
            up.u.ki.dwFlags |= KEYEVENTF_EXTENDEDKEY;
            inputs.Add(down);
            inputs.Add(up);
        }
        inputs.Add(Key(VK_LSHIFT, true));
        foreach (var batch in inputs.Chunk(200))
        {
            Send(batch);
            await Task.Delay(5);
        }
        await Task.Delay(60);
    }

    /// <summary>Presses Enter where the person is writing (the "press enter" voice command).</summary>
    public static Task PressEnterAsync() => PressKeyAsync(0x0D);

    public static Task PressTabAsync() => PressKeyAsync(0x09);

    /// <summary>Ctrl + A, then Backspace: empties the box being written in.</summary>
    public static async Task ClearAllAsync()
    {
        await WaitForKeysUpAsync();
        await Task.Delay(40);
        Send(Key(0x11, false), Key(0x41, false), Key(0x41, true), Key(0x11, true));
        await Task.Delay(60);
        Send(Key(0x08, false), Key(0x08, true));
    }

    /// <summary>Moves the cursor with the arrow keys.</summary>
    public static async Task MoveAsync(int presses, bool right)
    {
        if (presses <= 0) return;
        await WaitForKeysUpAsync();
        var inputs = new List<INPUT>(presses * 2);
        for (var i = 0; i < presses; i++)
            foreach (var up in new[] { false, true })
            {
                var key = Key(right ? (ushort)0x27 : (ushort)0x25, up);
                key.u.ki.dwFlags |= KEYEVENTF_EXTENDEDKEY;
                inputs.Add(key);
            }
        foreach (var batch in inputs.Chunk(200))
        {
            Send(batch);
            await Task.Delay(5);
        }
        await Task.Delay(40);
    }

    private static async Task PressKeyAsync(ushort vk)
    {
        await WaitForKeysUpAsync();
        await Task.Delay(40);
        Send(Key(vk, false), Key(vk, true));
    }

    /// <summary>Waits (briefly) until the person has let go of Ctrl, Shift, Alt and Win, which would change what a key or a click does.</summary>
    public static async Task WaitForKeysUpAsync()
    {
        for (var i = 0; i < 20; i++)
        {
            if (!IsDown(VK_LWIN) && !IsDown(VK_RWIN) && !IsDown(VK_MENU) && !IsDown(VK_SHIFT) && !IsDown(VK_CONTROL)) return;
            await Task.Delay(25);
        }
        // Still held: Shift + Ctrl + V would paste differently in some apps, so let those keys go for the app.
        Send(Key(VK_LSHIFT, true), Key(VK_RSHIFT, true), Key(VK_LMENU, true), Key(VK_RMENU, true), Key(VK_LCONTROL, true), Key(VK_RCONTROL, true));
        // Win too (Win + Ctrl + V isn't paste), masked so letting it go doesn't open Start.
        if (IsDown(VK_LWIN) || IsDown(VK_RWIN)) Send(Key(VK_MASK, false), Key(VK_MASK, true), Key(VK_LWIN, true), Key(VK_RWIN, true));
    }

    private static async Task<bool> SetTextAsync(string text, bool keepOutOfHistory)
    {
        var data = new DataObject();
        data.SetData(DataFormats.UnicodeText, text);
        if (keepOutOfHistory)
        {
            // Windows' clipboard history and cloud clipboard skip data that carries these.
            data.SetData("ExcludeClipboardContentFromMonitorProcessing", new MemoryStream(new byte[4]));
            data.SetData("CanIncludeInClipboardHistory", new MemoryStream(BitConverter.GetBytes(0)));
            data.SetData("CanUploadToCloudClipboard", new MemoryStream(BitConverter.GetBytes(0)));
        }
        for (var i = 0; i < 10; i++)
        {
            try { Clipboard.SetDataObject(data, copy: true); return true; }
            catch (System.Runtime.InteropServices.COMException) { await Task.Delay(30); }
        }
        return false;
    }

    /// <summary>A copy of what's on the clipboard now, in every form that can be read back.</summary>
    private static DataObject? Snapshot()
    {
        try
        {
            var current = Clipboard.GetDataObject();
            if (current is null) return null;
            var copy = new DataObject();
            var any = false;
            foreach (var f in current.GetFormats(autoConvert: false))
            {
                try
                {
                    var d = current.GetData(f, autoConvert: false);
                    if (d is null) continue;
                    copy.SetData(f, d);
                    any = true;
                }
                catch (Exception) { /* a form that can't be read back (another app's own objects) is left out; it never stops the typing */ }
            }
            return any ? copy : null;
        }
        catch (Exception e) { Log.Write("clipboard", e.GetType().Name + ": " + e.Message); return null; }
    }

    private static void Restore(DataObject data)
    {
        try { Clipboard.SetDataObject(data, copy: true); }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException) { Log.Write("clipboard", e); }
    }
}
