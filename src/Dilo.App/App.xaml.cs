using System.Windows;
using System.Windows.Threading;
using Dilo.App.Checks;
using Dilo.App.Dictation;
using Dilo.App.Platform;

namespace Dilo.App;

/// <summary>
/// Dilo starts in the tray and waits for the talk key.
/// "--background": start quietly (with Windows). "--quit": close the running Dilo (the installer uses it).
/// "--check-…" and "--screenshots": CI's checks on a real Windows (see Checks/SelfChecks.cs).
/// </summary>
public partial class App : Application
{
    private SingleInstance? _single;
    private DiloHost? _host;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var args = e.Args;
        DispatcherUnhandledException += OnUnhandled;

        if (args.Contains("--quit"))
        {
            SingleInstance.AskToQuit();
            Shutdown();
            return;
        }
        if (SelfChecks.Wants(args))
        {
            _ = SelfChecks.RunAsync(args);
            return;
        }

        _single = new SingleInstance();
        if (!_single.IsFirst)
        {
            _single.AskToShow();
            Shutdown();
            return;
        }

        try
        {
            _host = new DiloHost();
        }
        catch (Exception ex)
        {
            Log.Write("start", ex);
            MessageBox.Show("Dilo couldn't start: " + ex.Message, "Dilo by Noctera", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }
        _single.Listen(
            show: () => Dispatcher.BeginInvoke(_host.ShowSettings),
            quit: () => Dispatcher.BeginInvoke(_host.Quit));
        _host.Start(background: args.Contains("--background"));
    }

    private static void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Write("unhandled", e.Exception);
        // Dilo lives in the tray all day: one failed action shouldn't close it.
        e.Handled = true;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _single?.Dispose();
        base.OnExit(e);
    }
}
