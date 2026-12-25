using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Dilo.Core.Storage;

namespace Dilo.App.Platform;

/// <summary>
/// Dilo runs with administrator rights without asking each time, so its keys, its typing and its clicks also work
/// in apps that run as administrator themselves (Afina, Task Manager, an installer). Windows keeps an ordinary
/// program out of those. The installer (which Windows asks about once) registers a task, "\Noctera\Dilo", that starts
/// Dilo.exe with the highest rights this Windows account has. Opened any other way (Start menu, sign-in, an update),
/// Dilo hands its arguments to that task and steps aside.
/// Only the installed copy, in Program Files (which only administrators can change), is started this way.
/// </summary>
internal static class Elevation
{
    public const string TaskName = @"\Noctera\Dilo";
    public const string Folder = "Dilo by Noctera";
    private const string FromTask = "--from-task";
    // Always in the person's own folder (not where a test points Dilo's data): the copy the task starts must find it.
    private static string LaunchFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Noctera", "Dilo", "launch-args.json");
    private static bool? _elevated;

    public static string ExePath => Environment.ProcessPath ?? "";

    /// <summary>This Dilo has administrator rights.</summary>
    public static bool IsElevated => _elevated ??= Native.SelfElevated();

    /// <summary>In Program Files, where the installer puts it: the only copy the administrator task starts.</summary>
    public static bool IsInProgramFiles => ExePath.StartsWith(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Folder) + Path.DirectorySeparatorChar,
        StringComparison.OrdinalIgnoreCase);

    /// <summary>The task started this copy.</summary>
    public static bool StartedByTask(string[] args) => args.Contains(FromTask, StringComparer.OrdinalIgnoreCase);

    /// <summary>The arguments to act on: for a copy the task started, the ones the copy that stepped aside was given.</summary>
    public static string[] Args(string[] args)
    {
        if (!args.Contains(FromTask, StringComparer.OrdinalIgnoreCase)) return args;
        try
        {
            if (File.Exists(LaunchFile) && DateTime.UtcNow - File.GetLastWriteTimeUtc(LaunchFile) < TimeSpan.FromMinutes(1))
            {
                var saved = JsonSerializer.Deserialize<string[]>(File.ReadAllText(LaunchFile)) ?? [];
                File.Delete(LaunchFile);
                return saved.Where(a => a is not null).ToArray();
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        return [];
    }

    /// <summary>
    /// Starts the installed Dilo again through the task, with administrator rights and these arguments.
    /// False when this copy already has them, isn't the installed one, or the task isn't there or didn't start (an
    /// account without administrator rights): then this copy carries on as it is.
    /// </summary>
    public static bool Relaunch(string[] args)
    {
        if (IsElevated || !IsInProgramFiles) return false;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LaunchFile)!);
            File.WriteAllText(LaunchFile, JsonSerializer.Serialize(args));
            // Opened by the person, so this copy may put a window in front: the one the task starts may too.
            AllowSetForegroundWindow(-1);
            var ok = SchTasks("/Run", "/TN", TaskName) == 0;
            if (!ok) try { File.Delete(LaunchFile); } catch (IOException) { }
            return ok;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { return false; }
    }

    /// <summary>"Dilo.exe --register-elevation", run by the installer as administrator: makes (or replaces) the task.</summary>
    public static int Register()
    {
        using var id = System.Security.Principal.WindowsIdentity.GetCurrent();
        var file = Path.Combine(Path.GetTempPath(), $"Dilo-task-{Guid.NewGuid():N}.xml");
        try
        {
            File.WriteAllText(file, TaskXml(id.Name, ExePath), Encoding.Unicode);
            return SchTasks("/Create", "/TN", TaskName, "/XML", file, "/F");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { return 1; }
        finally { try { File.Delete(file); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
    }

    /// <summary>"Dilo.exe --unregister-elevation", run by the uninstaller.</summary>
    public static int Unregister()
    {
        try { return SchTasks("/Delete", "/TN", TaskName, "/F"); }
        catch (System.ComponentModel.Win32Exception) { return 1; }
    }

    /// <summary>
    /// Started only on demand (no trigger), with this account's highest rights, at normal priority (a task's own
    /// default is low, and Dilo has speech to recognise), never stopped for time or battery. Several may start at once
    /// (opening it twice): Dilo itself keeps to one.
    /// </summary>
    internal static string TaskXml(string user, string exe) => $"""
        <?xml version="1.0" encoding="UTF-16"?>
        <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
          <RegistrationInfo>
            <Author>Noctera</Author>
            <Description>Opens Dilo by Noctera with administrator rights, so your voice keys also work in apps that run as administrator, without Windows asking each time. Removed when Dilo is uninstalled.</Description>
          </RegistrationInfo>
          <Principals>
            <Principal id="Author">
              <UserId>{System.Security.SecurityElement.Escape(user)}</UserId>
              <LogonType>InteractiveToken</LogonType>
              <RunLevel>HighestAvailable</RunLevel>
            </Principal>
          </Principals>
          <Settings>
            <MultipleInstancesPolicy>Parallel</MultipleInstancesPolicy>
            <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
            <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
            <AllowHardTerminate>true</AllowHardTerminate>
            <StartWhenAvailable>false</StartWhenAvailable>
            <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
            <IdleSettings><StopOnIdleEnd>false</StopOnIdleEnd><RestartOnIdle>false</RestartOnIdle></IdleSettings>
            <AllowStartOnDemand>true</AllowStartOnDemand>
            <Enabled>true</Enabled>
            <Hidden>false</Hidden>
            <RunOnlyIfIdle>false</RunOnlyIfIdle>
            <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
            <Priority>4</Priority>
          </Settings>
          <Actions Context="Author">
            <Exec>
              <Command>{System.Security.SecurityElement.Escape(exe)}</Command>
              <Arguments>{FromTask}</Arguments>
              <WorkingDirectory>{System.Security.SecurityElement.Escape(Path.GetDirectoryName(exe) ?? "")}</WorkingDirectory>
            </Exec>
          </Actions>
        </Task>
        """;

    private static int SchTasks(params string[] args)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        foreach (var a in args) start.ArgumentList.Add(a);
        using var p = Process.Start(start);
        if (p is null) return -1;
        var output = p.StandardOutput.ReadToEndAsync();
        var errors = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(30000)) { try { p.Kill(); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { } return -1; }
        return p.ExitCode;
    }

    [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(int processId);
}

/// <summary>
/// What Dilo opens for the person (an app, a page, a new browser window) must not inherit Dilo's administrator
/// rights: a browser running as administrator is a risk, and other programs can no longer reach it. So Dilo asks
/// Explorer, which runs with the person's own rights, to open it. If that can't be done, it starts it with a copy of
/// Explorer's rights; and if that fails too, the caller opens it the plain way, so the command still works.
/// </summary>
internal static class Unelevated
{
    private static string? _said;

    /// <summary>Why the last try didn't work (for the log and CI's checks).</summary>
    internal static string? Problem { get; private set; }

    /// <summary>
    /// Opens a program (with arguments), a web address or a shell item with the person's own rights.
    /// False when Dilo has no more rights than they do, or it couldn't: then the caller starts it itself.
    /// </summary>
    public static bool Start(string file, params string[] arguments) => StartLine(file, string.Join(" ", arguments.Select(Quote)));

    /// <summary>The same, with the arguments as one line, as written, and optionally the folder to start in.</summary>
    public static bool StartLine(string file, string line, string? directory = null)
    {
        if (!Elevation.IsElevated) return false;
        var how = Try(file, line, directory);
        if (how != _said) Log.Write("start", how is null ? "couldn't open it with the person's own rights: opened as Dilo" : "opened with the person's own rights, " + how);
        _said = how;
        return how is not null;
    }

    /// <summary>How it was opened ("through Explorer", "with Explorer's rights"), or null.</summary>
    internal static string? Try(string file, string line, string? directory = null)
    {
        if (ThroughExplorer(file, line, directory)) return "through Explorer";
        if (WithExplorersRights(file, line, directory)) return "with Explorer's rights";
        return null;
    }

    /// <summary>Explorer itself opens it, as if double-clicked: its desktop window can be asked to from here.</summary>
    internal static bool ThroughExplorer(string file, string line, string? directory = null)
    {
        try
        {
            // Not on Dilo's own thread, and not for ever: Explorer may be busy or restarting.
            var asked = Task.Run(() =>
            {
                var type = Type.GetTypeFromCLSID(new Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39"), throwOnError: true)!; // ShellWindows
                dynamic windows = Activator.CreateInstance(type)!;
                dynamic? desktop;
                const int Desktop = 8, NeedDispatch = 1;
                try
                {
                    object where = 0, root = null!;
                    var hwnd = 0;
                    desktop = windows.FindWindowSW(ref where, ref root, Desktop, ref hwnd, NeedDispatch);
                }
                catch (Exception)
                {
                    // Some Windows versions want the plain values, not references to them.
                    desktop = windows.FindWindowSW(0, null, Desktop, 0, NeedDispatch);
                }
                if (desktop is null) { Problem = "Explorer has no desktop window"; return false; }
                dynamic shell = desktop.Document.Application;
                shell.ShellExecute(file, line, directory ?? "", "open", 1);
                return true;
            });
            // Still at it after a few seconds: it's Explorer's now, and opening it a second time would be worse.
            return !asked.Wait(TimeSpan.FromSeconds(6)) || asked.Result;
        }
        catch (Exception e)
        {
            Problem = e.GetBaseException().GetType().Name + ": " + e.GetBaseException().Message;
            Log.Write("start", "Explorer wasn't there to open it: " + e.GetBaseException().GetType().Name);
            return false;
        }
    }

    /// <summary>Started by Dilo, but with a copy of the rights Explorer has: the person's own.</summary>
    internal static bool WithExplorersRights(string file, string line, string? directory = null)
    {
        IntPtr process = IntPtr.Zero, token = IntPtr.Zero, mine = IntPtr.Zero;
        try
        {
            var shell = GetShellWindow();
            if (shell == IntPtr.Zero) { Problem = "no Explorer window"; return false; }
            Native.GetWindowThreadProcessId(shell, out var pid);
            process = Native.OpenProcess(Native.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (process == IntPtr.Zero || !Native.OpenProcessToken(process, TokenDuplicate, out token)) { Problem = "Explorer's rights couldn't be read"; return false; }
            if (!DuplicateTokenEx(token, 0x018B, IntPtr.Zero, 2, 1, out mine)) { Problem = "copying Explorer's rights: error " + Marshal.GetLastWin32Error(); return false; }
            // A program is started itself; anything else (a web address, an app from the Start menu) is handed to Explorer.
            var isProgram = file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(file);
            if (!isProgram && line.Length > 0) return false;
            var command = isProgram ? (Quote(file) + " " + line).TrimEnd()
                : Quote(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe")) + " " + Quote(file);
            var si = new STARTUPINFO { cb = Marshal.SizeOf<STARTUPINFO>() };
            if (!CreateProcessWithTokenW(mine, 0, null, new StringBuilder(command), 0, IntPtr.Zero, directory, ref si, out var made)) { Problem = "starting it: error " + Marshal.GetLastWin32Error(); return false; }
            Native.CloseHandle(made.hThread);
            Native.CloseHandle(made.hProcess);
            return true;
        }
        catch (Exception e) when (e is EntryPointNotFoundException or DllNotFoundException or System.ComponentModel.Win32Exception or ArgumentException)
        {
            Log.Write("start", e);
            return false;
        }
        finally
        {
            if (mine != IntPtr.Zero) Native.CloseHandle(mine);
            if (token != IntPtr.Zero) Native.CloseHandle(token);
            if (process != IntPtr.Zero) Native.CloseHandle(process);
        }
    }

    /// <summary>One argument, the way Windows programs read their command line.</summary>
    internal static string Quote(string a)
    {
        if (a.Length > 0 && a.IndexOfAny([' ', '\t', '"']) < 0) return a;
        var s = new StringBuilder("\"");
        var slashes = 0;
        foreach (var c in a)
        {
            if (c == '\\') { slashes++; continue; }
            if (c == '"') { s.Append('\\', slashes * 2 + 1); s.Append('"'); slashes = 0; continue; }
            s.Append('\\', slashes); slashes = 0; s.Append(c);
        }
        s.Append('\\', slashes * 2);
        return s.Append('"').ToString();
    }

    private const uint TokenDuplicate = 0x0002;

    [StructLayout(LayoutKind.Sequential)]
    private struct STARTUPINFO
    {
        public int cb;
        public IntPtr lpReserved, lpDesktop, lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2;
        public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_INFORMATION
    {
        public IntPtr hProcess, hThread;
        public int dwProcessId, dwThreadId;
    }

    [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool DuplicateTokenEx(IntPtr existing, uint access, IntPtr attributes, int impersonationLevel, int tokenType, out IntPtr made);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CreateProcessWithTokenW(IntPtr token, uint logonFlags, string? application, StringBuilder commandLine,
        uint creationFlags, IntPtr environment, string? directory, ref STARTUPINFO startupInfo, out PROCESS_INFORMATION made);
}
