using System.Windows;
using Dilo.App.Dictation;
using Dilo.Core.Speech;
using Dilo.Core.Storage;
using Forms = System.Windows.Forms;

namespace Dilo.App.Platform;

/// <summary>Dilo's icon by the clock: click to open Dilo; right-click for pause, the last dictation and quit.</summary>
internal sealed class Tray : IDisposable
{
    private readonly DiloHost _host;
    private readonly Forms.NotifyIcon _icon;
    private readonly Forms.ToolStripMenuItem _how, _pause, _copyLast, _handsFree;

    public Tray(DiloHost host)
    {
        _host = host;
        using var stream = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/Dilo.ico"))!.Stream;
        _icon = new Forms.NotifyIcon { Icon = new System.Drawing.Icon(stream), Visible = true };

        var menu = new Forms.ContextMenuStrip { ShowImageMargin = false };
        var title = new Forms.ToolStripMenuItem("Dilo by Noctera") { Enabled = false, Font = new System.Drawing.Font(menu.Font, System.Drawing.FontStyle.Bold) };
        _how = new Forms.ToolStripMenuItem { Enabled = false };
        var open = new Forms.ToolStripMenuItem("Open Dilo", null, (_, _) => _host.ShowSettings());
        _pause = new Forms.ToolStripMenuItem("Pause Dilo", null, (_, _) => _host.SetPaused(!_host.Settings.Paused));
        _copyLast = new Forms.ToolStripMenuItem("Copy the last dictation", null, (_, _) => CopyLast());
        _handsFree = new Forms.ToolStripMenuItem("Turn on hands-free", null, (_, _) => _host.SetHandsFree(!_host.Settings.HandsFree));
        var help = new Forms.ToolStripMenuItem("What can I say?", null, (_, _) => _host.ShowHelp());
        var update = new Forms.ToolStripMenuItem("Check for updates", null, (_, _) => { _host.ShowSettings(); _ = _host.Window?.UpdateAsync(); });
        var quit = new Forms.ToolStripMenuItem("Quit Dilo", null, (_, _) => _host.Quit());
        menu.Items.AddRange(new Forms.ToolStripItem[] { title, _how, new Forms.ToolStripSeparator(), open, help, _handsFree, _pause, _copyLast, update, new Forms.ToolStripSeparator(), quit });
        _icon.ContextMenuStrip = menu;
        _icon.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) _host.ShowSettings(); };
        _icon.BalloonTipClicked += (_, _) => _host.ShowSettings();
        Refresh();
    }

    public void Refresh()
    {
        var key = _host.Settings.TalkKeyName;
        _how.Text = _host.Settings.Paused ? "Paused" : $"Hold {key} to dictate, {_host.Settings.CommandShortcut.Name} to command"
            + (_host.Settings.SendKey ? $", {_host.Settings.SendShortcut.Name} to talk to {_host.Settings.SendTo}" : "");
        _pause.Text = _host.Settings.Paused ? "Turn Dilo back on" : "Pause Dilo";
        _handsFree.Text = _host.Settings.HandsFree ? "Turn off hands-free" : "Turn on hands-free";
        _copyLast.Enabled = _host.History.Items.Count > 0;
        var state = _host.Settings.Paused ? "paused"
            : _host.Listener.Engine is { } e ? $"{key} to dictate, {_host.Settings.CommandShortcut.Name} to command"
            : _host.Loading is not null ? "getting ready" : "needs a voice engine";
        _icon.Text = $"Dilo by Noctera: {state}";
    }

    private void CopyLast()
    {
        if (_host.History.Items.FirstOrDefault() is { } last)
            try { Clipboard.SetText(last.Text); } catch (System.Runtime.InteropServices.COMException) { }
    }

    public void Notify(string title, string text) => _icon.ShowBalloonTip(6000, title, text, Forms.ToolTipIcon.None);

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }
}
