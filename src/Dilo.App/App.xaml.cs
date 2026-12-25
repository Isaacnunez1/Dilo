using System.Windows;
using System.Windows.Threading;
using Dilo.App.Checks;
using Dilo.App.Dictation;
using Dilo.App.Platform;

namespace Dilo.App;

/// <summary>
/// Dilo starts in the tray and waits for the talk key.
/// "--background": start quietly (with Windows). "--quit": close the running Dilo (the installer uses it).
/// Installed, it runs with administrator rights, through a task the installer makes (see Platform/Elevation.cs).
/// "--check-…" and "--screenshots": CI's checks on a real Windows (see Checks/SelfChecks.cs).
/// </summary>
public partial class App : Application
{
    private SingleInstance? _single;
    private DiloHost? _host;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // A copy the administrator task started acts on what the copy that stepped aside was given.
        var args = Elevation.Args(e.Args);
        DispatcherUnhandledException += OnUnhandled;
        // Off Dilo's own thread too: at least the log says what it was.
        AppDomain.CurrentDomain.UnhandledException += (_, u) => { if (u.ExceptionObject is Exception x) Log.Write("crash", x); };
        TaskScheduler.UnobservedTaskException += (_, u) => { Log.Write("task", u.Exception.GetBaseException()); u.SetObserved(); };
        // The tray icon is Windows Forms: without this, an error after clicking it shows a raw "Microsoft .NET" box.
        System.Windows.Forms.Application.ThreadException += (_, t) =>
        {
            Log.Write("tray", t.Exception);
            MessageBox.Show("Dilo couldn't do that: " + t.Exception.Message, "Dilo by Noctera", MessageBoxButton.OK, MessageBoxImage.Warning);
        };

        // The installer and the uninstaller, as administrator: the task that opens Dilo with administrator rights.
        if (args.Contains("--register-elevation")) { Shutdown(Elevation.Register()); return; }
        if (args.Contains("--unregister-elevation")) { Shutdown(Elevation.Unregister()); return; }
        // Opened from the Start menu or at sign-in: the same Dilo, started again with administrator rights, takes over.
        // A copy the task itself started never hands over again: if it didn't get administrator rights (an account
        // that has none), it carries on without them instead of starting itself over and over.
        if (!Elevation.StartedByTask(e.Args) && !SelfChecks.Wants(args) && Elevation.Relaunch(args)) { Shutdown(); return; }

        if (args.Contains("--quit"))
        {
            // A Dilo someone started as administrator can't be asked by this one: don't hang about (the installer waits for this).
            try { SingleInstance.AskToQuit(); }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.IO.IOException) { Log.Write("quit", ex); }
            Shutdown();
            return;
        }
        if (SelfChecks.Wants(args))
        {
            _ = SelfChecks.RunAsync(args);
            return;
        }

        try
        {
            _single = new SingleInstance();
            if (!_single.IsFirst)
            {
                _single.AskToShow();
                Shutdown();
                return;
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.IO.IOException or WaitHandleCannotBeOpenedException)
        {
            // Another Dilo is running with other rights (as administrator): this one steps aside.
            Log.Write("start", ex);
            // At sign-in there's nothing to say: Dilo is running, which is all that was wanted.
            if (!args.Contains("--background"))
                MessageBox.Show("Dilo is already running, with administrator rights. Open it from its tray icon by the clock, or close it there first (Quit Dilo).", "Dilo by Noctera", MessageBoxButton.OK, MessageBoxImage.Information);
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
        try { _host.Start(background: args.Contains("--background")); }
        catch (Exception ex)
        {
            // The window didn't open, but the keys and the tray are there: say so instead of sitting silent.
            Log.Write("start", ex);
            MessageBox.Show("Dilo started, but its window couldn't open: " + ex.Message + "\n\nYour keys still work. Try opening Dilo from its tray icon.", "Dilo by Noctera", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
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
