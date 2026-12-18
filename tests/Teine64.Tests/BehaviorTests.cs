using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

internal static class BehaviorTests
{
    private const BindingFlags PrivateStatic = BindingFlags.NonPublic | BindingFlags.Static;

    private static int Main(string[] args)
    {
        string? mutexProbe = Environment.GetEnvironmentVariable("TEINE64_TEST_MUTEX_PROBE");
        if (mutexProbe != null)
        {
            string name = Environment.GetEnvironmentVariable("TEINE64_TEST_MUTEX_NAME")
                ?? throw new InvalidOperationException("No test mutex name.");
            using var instance = new SingleInstanceGuard(name);
            File.WriteAllText(mutexProbe, instance.IsFirstInstance ? "1" : "0");
            return 0;
        }

        string? probe = Environment.GetEnvironmentVariable("TEINE64_TEST_STARTUP_PROBE");
        if (probe != null)
        {
            File.WriteAllText(probe, Environment.ProcessId.ToString());
            return 0;
        }

        CheckStartupCommand();
        Console.WriteLine("PASS: Startup command validation, escaping, and launch");
        CheckSingleInstanceGuard();
        Console.WriteLine("PASS: Single-instance mutex ownership");
        CheckStartMenuShortcut();
        Console.WriteLine("PASS: Start Menu shortcut creation and removal");
        CheckMouseInput();
        CheckMouseSchedule();
        CheckSessionAndPowerTransitions();
        Console.WriteLine("PASS: Mouse simulation auto-stops on lock/sleep/hibernate and auto-resumes");
        Console.WriteLine("PASS: Mouse movement payload, 45-second scheduling, and Win32 INPUT layout");
        CheckPauses();
        Console.WriteLine("PASS: Manual pause/resume, timed resume, and deadline cancellation");
        if (args.Contains("--tray"))
        {
            CheckTrayIcon();
            Console.WriteLine("PASS: Tray icon registration and removal");
        }
        return 0;
    }

    private static void CheckSingleInstanceGuard()
    {
        string name = @"Local\Teine64.Tests." + Guid.NewGuid().ToString("N");
        using (var first = new SingleInstanceGuard(name))
        {
            Require(first.IsFirstInstance, "The first instance did not acquire the mutex.");
            using var second = new SingleInstanceGuard(name);
            Require(!second.IsFirstInstance, "A second instance acquired the same mutex.");

            string root = Path.Combine(Path.GetTempPath(), "Teine64-mutex-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            string marker = Path.Combine(root, "acquired");
            var start = new ProcessStartInfo(Environment.ProcessPath
                ?? throw new InvalidOperationException("No test executable path."))
            {
                UseShellExecute = false,
                CreateNoWindow = true
            };
            start.Environment["TEINE64_TEST_MUTEX_PROBE"] = marker;
            start.Environment["TEINE64_TEST_MUTEX_NAME"] = name;
            try
            {
                using var child = Process.Start(start) ?? throw new InvalidOperationException("Could not launch mutex probe.");
                if (!child.WaitForExit(30_000))
                {
                    child.Kill(entireProcessTree: true);
                    child.WaitForExit();
                    throw new InvalidOperationException("Mutex probe did not exit.");
                }
                Require(child.ExitCode == 0, "Mutex probe failed.");
                Require(File.Exists(marker) && File.ReadAllText(marker) == "0",
                    "A second process acquired the mutex already held by the first.");
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        using var afterRelease = new SingleInstanceGuard(name);
        Require(afterRelease.IsFirstInstance, "The mutex was not released when the first instance exited.");
    }

    private static void CheckStartMenuShortcut()
    {
        string root = Path.Combine(Path.GetTempPath(), "Teine64-shortcut-tests-" + Guid.NewGuid().ToString("N"));
        string shortcutPath = Path.Combine(root, "Teine64.lnk");
        string executablePath = Environment.ProcessPath ?? throw new InvalidOperationException("No test executable path.");
        try
        {
            StartMenuShortcut.Create(executablePath, shortcutPath);
            Require(File.Exists(shortcutPath) && new FileInfo(shortcutPath).Length > 0,
                "The Start Menu shortcut was not created.");
            StartMenuShortcut.Remove(shortcutPath);
            Require(!File.Exists(shortcutPath), "The Start Menu shortcut was not removed.");
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    private static void CheckStartupCommand()
    {
        foreach (string invalid in new[] { "relative.exe", "C:\\bad\"path.exe", "C:\\bad\r\npath.exe" })
        {
            bool rejected = false;
            try { StartupRegistration.CreateCommand(invalid); }
            catch (ArgumentException) { rejected = true; }
            Require(rejected, "Unsafe Startup command path was accepted.");
        }

        string root = Path.Combine(Path.GetTempPath(), "Teine64-tests-" + Guid.NewGuid().ToString("N"));
        string destination = Path.Combine(root, "spaces %PATH% ! & \u00e9");
        Directory.CreateDirectory(destination);
        try
        {
            string executable = Environment.ProcessPath ?? throw new InvalidOperationException("No test executable path.");
            foreach (string extension in new[] { ".exe", ".dll", ".deps.json", ".runtimeconfig.json" })
            {
                string name = Path.GetFileNameWithoutExtension(executable) + extension;
                File.Copy(Path.Combine(AppContext.BaseDirectory, name), Path.Combine(destination, name));
            }

            string commandPath = Path.Combine(root, "startup.cmd");
            string marker = Path.Combine(root, "launched");
            File.WriteAllText(commandPath,
                StartupRegistration.CreateCommand(Path.Combine(destination, Path.GetFileName(executable))),
                new UTF8Encoding(false));
            var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe")
            {
                Arguments = $"/d /c \"\"{commandPath}\"\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            start.Environment["TEINE64_TEST_STARTUP_PROBE"] = marker;
            using var command = Process.Start(start) ?? throw new InvalidOperationException("Could not launch Startup command.");
            var output = command.StandardOutput.ReadToEndAsync();
            var error = command.StandardError.ReadToEndAsync();
            if (!command.WaitForExit(30_000))
            {
                command.Kill(entireProcessTree: true);
                command.WaitForExit();
                throw new InvalidOperationException("Startup command did not exit. " + output.Result + error.Result);
            }
            Require(command.ExitCode == 0, "Startup command failed.");
            Require(SpinWait.SpinUntil(() => File.Exists(marker) && new FileInfo(marker).Length > 0, 10_000),
                "Startup command did not launch the executable with special characters in its path.");
            int processId = int.Parse(File.ReadAllText(marker));
            try
            {
                using var child = Process.GetProcessById(processId);
                Require(child.WaitForExit(10_000), "Startup probe did not exit.");
            }
            catch (ArgumentException) { /* Probe already exited. */ }
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static void CheckMouseInput()
    {
        var inputs = (Array)Call("CreateMouseInputs")!;
        Require(inputs.Length == 2, "Mouse movement must contain two inputs.");
        Require(Marshal.SizeOf(inputs.GetValue(0)!) == (Environment.Is64BitProcess ? 40 : 28),
            "INPUT has the wrong native size; SendInput would reject keyboard and mouse events.");
        for (int i = 0; i < inputs.Length; i++)
        {
            object input = inputs.GetValue(i)!;
            Require((uint)Member(input, "type") == 0, "Expected mouse input.");
            object mouse = Member(Member(input, "U"), "mi");
            Require((int)Member(mouse, "dx") == (i == 0 ? 1 : -1), "Mouse movement must return to its starting position.");
            Require((int)Member(mouse, "dy") == 0, "Unexpected vertical movement.");
            Require((uint)Member(mouse, "dwFlags") == 1, "Expected relative movement.");
        }
    }

    private static void CheckSessionAndPowerTransitions()
    {
        const uint powerBroadcast = 0x0218, sessionChange = 0x02B1;
        var now = DateTime.UtcNow;
        Set("_active", true);
        Set("_simulateMouse", true);
        Set("_nextMouseMove", now.AddSeconds(30));

        foreach (var (block, unblock, message) in new[]
        {
            (0x4, 0x12, powerBroadcast),  // suspend/hibernate -> automatic resume
            (0x4, 0x7, powerBroadcast),   // suspend/hibernate -> user resume
            (0x7, 0x8, sessionChange),    // lock -> unlock
            (0x2, 0x1, sessionChange),    // console disconnect -> connect
            (0x4, 0x3, sessionChange),    // remote disconnect -> connect
        })
        {
            Call("WndProc", (nint)0, message, (nint)block, (nint)0);
            Require(!(bool)Call("TryScheduleMouseMove", now.AddHours(1))!, $"Mouse simulation ran while blocked (event {block:X}).");
            Require(Get<bool>("_simulateMouse"), "Blocked input disabled mouse simulation.");
            Set("_nextMouseMove", now.AddSeconds(30));
            Set("_simulateMouse", false); // keep WndProc's refresh from sending real input
            Call("WndProc", (nint)0, message, (nint)unblock, (nint)0);
            Set("_simulateMouse", true);
            Require((bool)Call("TryScheduleMouseMove", now)!, $"Mouse simulation did not resume immediately (event {unblock:X}).");
        }

        // Locked across hibernate: resuming from hibernate must wait until the session is unlocked.
        Call("WndProc", (nint)0, sessionChange, (nint)0x7, (nint)0);
        Call("WndProc", (nint)0, powerBroadcast, (nint)0x4, (nint)0);
        Call("WndProc", (nint)0, powerBroadcast, (nint)0x12, (nint)0);
        Require(!(bool)Call("TryScheduleMouseMove", now.AddHours(1))!, "Mouse simulation ran on the lock screen after resume.");
        Set("_simulateMouse", false);
        Call("WndProc", (nint)0, sessionChange, (nint)0x8, (nint)0);
        Set("_simulateMouse", true);
        Require((bool)Call("TryScheduleMouseMove", now)!, "Mouse simulation did not resume after unlock.");
        Set("_active", false);
    }

    private static void CheckPauses()
    {
        Set("_simulateMouse", false);
        Set("_simulateKeypressMode", false);
        try
        {
            Set("_active", true);
            Call("Toggle");
            Require(!Get<bool>("_active"), "Stop did not pause activity.");
            Require((PreviousExecutionState(0x80000000) & 3) == 0, "Stop left a power request on the window thread.");
            var overdue = DateTime.UtcNow.AddMinutes(-1);
            Set("_simulateMouse", true);
            Set("_simulateKeypressMode", true);
            Set("_nextMouseMove", overdue);
            Set("_nextKeypress", overdue);
            Call("RefreshActivity");
            Require(Get<DateTime>("_nextMouseMove") == overdue && Get<DateTime>("_nextKeypress") == overdue,
                "Paused activity still ran simulated input.");
            Set("_simulateMouse", false);
            Set("_simulateKeypressMode", false);
            Call("Toggle");
            Require(Get<bool>("_active"), "Start did not resume activity.");
            Require((PreviousExecutionState(0x80000003) & 3) == 3, "Start did not request system and display wakefulness.");

            Call("PauseForMinutes", 5);
            Require(!Get<bool>("_active") && Get<bool>("_timedPause"), "Timed pause did not start.");
            Set("_timedPauseEnd", DateTime.UtcNow.AddSeconds(-1));
            Call("BuildTooltip");
            Require(!Get<bool>("_active"), "Reading the tooltip must not resume activity.");
            Call("RefreshActivity");
            Require(Get<bool>("_active") && !Get<bool>("_timedPause") && Get<object?>("_timedPauseEnd") == null,
                "Expired timed pause did not resume and clear the deadline.");

            Call("PauseForMinutes", 15);
            Call("Toggle");
            Require(Get<bool>("_active") && !Get<bool>("_timedPause") && Get<object?>("_timedPauseEnd") == null,
                "Manual resume did not cancel the pending timed pause.");
            Call("Toggle");
            Call("RefreshActivity");
            Require(!Get<bool>("_active"), "Cancelled timed pause unexpectedly resumed a manual stop.");
        }
        finally
        {
            Set("_active", false);
            Call("ApplyExecutionState");
        }
    }

    private static void CheckMouseSchedule()
    {
        var now = DateTime.UtcNow;
        Set("_active", true);
        Set("_simulateMouse", true);
        Set("_nextMouseMove", DateTime.MinValue);
        Require((bool)Call("TryScheduleMouseMove", now)!, "First mouse movement was not immediate.");
        Require(!(bool)Call("TryScheduleMouseMove", now.AddMilliseconds(44_999))!, "Mouse movement ran before 45 seconds.");
        Require((bool)Call("TryScheduleMouseMove", now.AddSeconds(45))!, "Mouse movement did not run at 45 seconds.");
        Require(!(bool)Call("TryScheduleMouseMove", now.AddSeconds(45))!, "Mouse movement ran twice at the same deadline.");
        Set("_active", false);
        Require(!(bool)Call("TryScheduleMouseMove", now.AddSeconds(90))!, "Mouse movement was scheduled while stopped.");
        Set("_active", true);
        Set("_simulateMouse", false);
        Require(!(bool)Call("TryScheduleMouseMove", now.AddSeconds(90))!, "Mouse movement was scheduled when disabled.");
        Set("_active", false);
    }

    private static uint PreviousExecutionState(uint state) =>
        (uint)Call("SetThreadExecutionState", state)!;

    private static void CheckTrayIcon()
    {
        nint window = (nint)Call("CreateWindowEx", 0u, "STATIC", "Teine64 regression check", 0u,
            0, 0, 0, 0, (nint)0, (nint)0, (nint)0, (nint)0)!;
        Require(window != 0, "Could not create the test tray owner window.");
        Set("_hWnd", window);
        try
        {
            Call("AddTrayIcon");
            var identifier = new NotifyIconIdentifier
            {
                Size = (uint)Marshal.SizeOf<NotifyIconIdentifier>(),
                Window = window,
                Id = 1
            };
            Require(Shell_NotifyIconGetRect(ref identifier, out _) == 0,
                "The shell did not register the tray icon.");
            Call("RemoveTrayIcon");
            Require(Shell_NotifyIconGetRect(ref identifier, out _) != 0,
                "The shell did not remove the tray icon.");
        }
        finally
        {
            Call("RemoveTrayIcon");
            Set("_hWnd", (nint)0);
            DestroyWindow(window);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NotifyIconIdentifier
    {
        public uint Size;
        public nint Window;
        public uint Id;
        public Guid Guid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("shell32.dll")]
    private static extern int Shell_NotifyIconGetRect(ref NotifyIconIdentifier identifier, out Rect rect);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(nint window);

    private static object Member(object value, string name) =>
        value.GetType().GetField(name)!.GetValue(value)!;

    private static object? Call(string name, params object[] args) =>
        typeof(Program).GetMethod(name, PrivateStatic)!.Invoke(null, args);

    private static T Get<T>(string name) =>
        (T)typeof(Program).GetField(name, PrivateStatic)!.GetValue(null)!;

    private static void Set(string name, object value) =>
        typeof(Program).GetField(name, PrivateStatic)!.SetValue(null, value);

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
