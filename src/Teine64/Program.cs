using System;
using System.Runtime.InteropServices;
using System.Reflection;
using System.IO;

// Minimal NativeAOT Win32 tray utility to keep system awake.
// No WinForms/WPF dependency for maximal size reduction.

internal static partial class Program
{
    private const int WM_DESTROY = 0x0002;
    private const int WM_COMMAND = 0x0111;
    private const int WM_USER = 0x0400;
    private const int WM_TIMER = 0x0113;
    private const int WM_CLOSE = 0x0010;
    private const int WM_POWERBROADCAST = 0x0218;
    private const int PBT_APMSUSPEND = 0x0004;
    private const int PBT_APMRESUMESUSPEND = 0x0007;
    private const int PBT_APMRESUMEAUTOMATIC = 0x0012;
    private const int WM_WTSSESSION_CHANGE = 0x02B1;
    private const int WTS_CONSOLE_CONNECT = 0x1;
    private const int WTS_CONSOLE_DISCONNECT = 0x2;
    private const int WTS_REMOTE_CONNECT = 0x3;
    private const int WTS_REMOTE_DISCONNECT = 0x4;
    private const int WTS_SESSION_LOCK = 0x7;
    private const int WTS_SESSION_UNLOCK = 0x8;
    private const int NIF_MESSAGE = 0x0001;
    private const int NIF_ICON = 0x0002;
    private const int NIF_TIP = 0x0004;
    private const int NIM_ADD = 0x0000;
    private const int NIM_MODIFY = 0x0001;
    private const int NIM_DELETE = 0x0002;
    private const int ID_TOGGLE = 1001;
    private const int ID_EXIT = 1002;
    private const int ID_PAUSE5 = 1003;
    private const int ID_ABOUT = 1004;
    private const int ID_PAUSE15 = 1005;
    private const int ID_PAUSE30 = 1006;
    private const int ID_PAUSE60 = 1007;
    private const int ID_AUTOSTART = 1010;
    private const int TPM_RIGHTBUTTON = 0x0002;
    private const int WM_RBUTTONUP = 0x0205;
    private const int WM_LBUTTONDBLCLK = 0x0203;
    private const uint ES_CONTINUOUS = 0x80000000;
    private const uint ES_DISPLAY_REQUIRED = 0x00000002;
    private const uint ES_SYSTEM_REQUIRED = 0x00000001;
    private const int NIF_INFO = 0x0010;

    private static bool _autostart;
    private static bool _simulateKeypressMode = false;
    private const int ID_SIMKEY = 1011;
    private const int ID_MOUSE = 1012;
    private static bool _simulateMouse = true;
    private static DateTime _nextMouseMove;
    private static DateTime _nextKeypress;
    private static bool _systemSuspended;
    private static bool _sessionLocked;
    private static bool _sessionDisconnected;
    private static bool _sessionNotifications;
    private static bool InputAvailable => !_systemSuspended && !_sessionLocked && !_sessionDisconnected;


    private static bool _active = true;
    private static nint _hWnd;
    private static uint _trayMsgId;
    private static bool _timedPause;
    private static nint _hInstance;
    private static nint _iconActive;
    private static nint _iconPaused;
    private static DateTime? _timedPauseEnd;

    public static int Main(string[] args)
    {
        using var singleInstance = new SingleInstanceGuard(@"Local\Teine64");
        if (!singleInstance.IsFirstInstance)
            return 0;

        // Load persisted config (if any) before parsing args
        LoadConfig();
        bool startPausedArg = HasArg(args, "--paused");
        if (startPausedArg)
            _active = false;
        // else keep whatever persisted state said (default true)
        _autostart = StartupRegistration.IsEnabled;
        _hInstance = GetModuleHandle(null);
        _trayMsgId = WM_USER + 1;

        RegisterWindowClass();
        _hWnd = CreateWindowEx(0, "Teine64Hidden", "Teine64", 0, 0, 0, 0, 0, 0, 0, _hInstance, 0);
        if (_hWnd == 0)
            return 1;

        _iconActive = CreateTeaIcon(full:true);
        _iconPaused = CreateTeaIcon(full:false);
        _sessionNotifications = WTSRegisterSessionNotification(_hWnd, 0);
        AddTrayIcon();
        ApplyExecutionState();
        RefreshActivity();
        if (SetTimer(_hWnd, 1, 1000, 0) == 0)
        {
            ReportError("Could not start the activity timer.");
            Quit();
            return 1;
        }

        MSG msg;
        while (GetMessage(out msg, 0, 0, 0) != 0)
        {
            TranslateMessage(ref msg);
            DispatchMessage(ref msg);
        }
        return 0;
    }


    private static bool HasArg(string[] args, string flag)
    {
        foreach (var a in args) if (string.Equals(a, flag, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    // --- Simulate Shift+F15 mode ---
    private static void ToggleSimKeyMode()
    {
        _simulateKeypressMode = !_simulateKeypressMode;
        SaveConfig();
        ModifyTrayIcon();
    }

    private static void RefreshActivity()
    {
        var now = DateTime.UtcNow;
        if (_timedPause && _timedPauseEnd <= now)
        {
            _timedPause = false;
            _timedPauseEnd = null;
            _active = true;
            _nextMouseMove = DateTime.MinValue;
            ApplyExecutionState();
            ShowBalloon("Teine64", "Auto-resumed after timed pause.");
        }
        if (TryScheduleMouseMove(now))
            SendActivityInput(CreateMouseInputs());
        if (_active && _simulateKeypressMode && InputAvailable && now >= _nextKeypress)
        {
            _nextKeypress = now.AddSeconds(59);
            SimulateKeypress();
        }
        ModifyTrayIcon();
    }

    private static bool TryScheduleMouseMove(DateTime now)
    {
        if (!_active || !_simulateMouse || !InputAvailable || now < _nextMouseMove)
            return false;
        _nextMouseMove = now.AddSeconds(45);
        return true;
    }

    private static void HandlePowerChange(int eventType)
    {
        if (eventType == PBT_APMSUSPEND)
            _systemSuspended = true;
        else if (eventType is PBT_APMRESUMESUSPEND or PBT_APMRESUMEAUTOMATIC)
            ResumeInput(() => _systemSuspended = false);
    }

    private static void HandleSessionChange(int eventType)
    {
        switch (eventType)
        {
            case WTS_SESSION_LOCK: _sessionLocked = true; break;
            case WTS_SESSION_UNLOCK: ResumeInput(() => _sessionLocked = false); break;
            case WTS_CONSOLE_DISCONNECT or WTS_REMOTE_DISCONNECT: _sessionDisconnected = true; break;
            case WTS_CONSOLE_CONNECT or WTS_REMOTE_CONNECT: ResumeInput(() => _sessionDisconnected = false); break;
        }
        ModifyTrayIcon();
    }

    private static void ResumeInput(Action clearBlock)
    {
        bool wasAvailable = InputAvailable;
        clearBlock();
        if (!wasAvailable && InputAvailable)
        {
            _nextMouseMove = DateTime.MinValue;
            _nextKeypress = DateTime.MinValue;
        }
    }

    private static INPUT[] CreateMouseInputs()
    {
        INPUT[] inputs = new INPUT[2];
        inputs[0].U.mi.dx = 1;
        inputs[0].U.mi.dwFlags = 0x0001;
        inputs[1].U.mi.dx = -1;
        inputs[1].U.mi.dwFlags = 0x0001;
        return inputs;
    }

    // Secure desktops reject SendInput; retry on the next scheduled tick instead of disabling the mode.
    private static void SendActivityInput(INPUT[] inputs) =>
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());

    private static void SimulateKeypress()
    {
        if (!_active) return;
        // Simulate Shift+F15 using SendInput
        INPUT[] inputs = new INPUT[4];
        // Shift down
        inputs[0].type = 1; // Keyboard
        inputs[0].U.ki.wVk = 0x10; // VK_SHIFT
        // F15 down
        inputs[1].type = 1;
        inputs[1].U.ki.wVk = 0x7E; // VK_F15
        // F15 up
        inputs[2].type = 1;
        inputs[2].U.ki.wVk = 0x7E;
        inputs[2].U.ki.dwFlags = 2; // KEYEVENTF_KEYUP
        // Shift up
        inputs[3].type = 1;
        inputs[3].U.ki.wVk = 0x10;
        inputs[3].U.ki.dwFlags = 2;
        SendActivityInput(inputs);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public InputUnion U;
    }
    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public KEYBDINPUT ki;
        [FieldOffset(0)] public MOUSEINPUT mi;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public nuint dwExtraInfo;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public nint dwExtraInfo;
    }
    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    private static void RegisterWindowClass()
    {
    _wndProcDelegate = WndProc; // direct delegate
        WNDCLASS wc = new()
        {
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProcDelegate),
            hInstance = _hInstance,
            lpszClassName = "Teine64Hidden"
        };
        RegisterClass(ref wc);
    }

    private static void AddTrayIcon() => UpdateTrayIcon(NIM_ADD);
    private static void ModifyTrayIcon() => UpdateTrayIcon(NIM_MODIFY);

    private static void UpdateTrayIcon(int message)
    {
        NOTIFYICONDATA data = new()
        {
            cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATA>(),
            hWnd = _hWnd,
            uID = 1,
            uFlags = NIF_MESSAGE | NIF_TIP | NIF_ICON,
            uCallbackMessage = _trayMsgId,
            hIcon = GetCurrentIcon(),
            szTip = BuildTooltip()
        };
        Shell_NotifyIcon(message, ref data);
    }

    private static string BuildTooltip()
    {
        if (_active)
        {
            string input = (_simulateMouse ? " | Mouse" : "") + (_simulateKeypressMode ? " | SimKey" : "");
            return "Teine64 - Running" + (input.Length > 0 && !InputAvailable ? " | Input waiting" : input);
        }
        if (_timedPause && _timedPauseEnd.HasValue)
        {
            var remaining = _timedPauseEnd.Value - DateTime.UtcNow;
            return $"Teine64 - Paused {Math.Max(0,(int)remaining.TotalMinutes)}m{Math.Max(0,remaining.Seconds):D2}s";
        }
    return _simulateKeypressMode ? "Teine64 - SimKey Paused" : "Teine64 - Paused";
    }

    private static void RemoveTrayIcon()
    {
        NOTIFYICONDATA data = new()
        {
            cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATA>(),
            hWnd = _hWnd,
            uID = 1
        };
        Shell_NotifyIcon(NIM_DELETE, ref data);
    }

    private static void Toggle()
    {
        _active = !_active;
        if (_active && _timedPause)
        {
            // Manual resume cancels timed pause.
            _timedPause = false;
            _timedPauseEnd = null;
        }
        else if (!_active)
        {
            // Manual pause cancels any pending timed resume.
            _timedPause = false;
            _timedPauseEnd = null;
        }
        ApplyExecutionState();
        if (_active)
        {
            _nextMouseMove = DateTime.MinValue;
            RefreshActivity();
        }
        ModifyTrayIcon();
    }

    private static void ApplyExecutionState()
    {
        if (_active)
        {
            if (SetThreadExecutionState(ES_CONTINUOUS | ES_DISPLAY_REQUIRED | ES_SYSTEM_REQUIRED) == 0)
                ReportError("Windows could not enable sleep prevention.");
        }
        else
        {
            if (SetThreadExecutionState(ES_CONTINUOUS) == 0)
                ReportError("Windows could not clear sleep prevention.");
        }
    }

    private static nint WndProc(nint hWnd, uint msg, nint wParam, nint lParam)
    {
        if (msg == _trayMsgId)
        {
            int ev = (int)lParam;
            if (ev == WM_RBUTTONUP) ShowContextMenu();
            else if (ev == WM_LBUTTONDBLCLK) Toggle();
        }
        else if (msg == WM_TIMER && wParam == 1)
        {
            RefreshActivity();
            return 0;
        }
        else if (msg == WM_POWERBROADCAST)
        {
            HandlePowerChange((int)wParam);
            if (InputAvailable) RefreshActivity();
            return 1;
        }
        else if (msg == WM_WTSSESSION_CHANGE)
        {
            HandleSessionChange((int)wParam);
            if (InputAvailable) RefreshActivity();
            return 0;
        }
        else if (msg == WM_COMMAND)
        {
            int id = LOWORD(wParam);
            switch (id)
            {
                case ID_TOGGLE:
                    Toggle();
                    break;
                case ID_PAUSE5:
                    PauseForMinutes(5);
                    break;
                case ID_PAUSE15:
                    PauseForMinutes(15);
                    break;
                case ID_PAUSE30:
                    PauseForMinutes(30);
                    break;
                case ID_PAUSE60:
                    PauseForMinutes(60);
                    break;
                case ID_AUTOSTART:
                    ToggleAutostart();
                    break;
                case ID_SIMKEY:
                    ToggleSimKeyMode();
                    break;
                case ID_MOUSE:
                    _simulateMouse = !_simulateMouse;
                    _nextMouseMove = DateTime.MinValue;
                    SaveConfig();
                    RefreshActivity();
                    break;
                case ID_ABOUT:
                    ShowAbout();
                    break;
                case ID_EXIT:
                    Quit();
                    break;
            }
        }
        else if (msg == WM_DESTROY || msg == WM_CLOSE)
        {
            Quit();
            return 0;
        }
        return DefWindowProc(hWnd, msg, wParam, lParam);
    }

    private static void ShowContextMenu()
    {
        nint hMenu = CreatePopupMenu();
        AppendMenu(hMenu, 0x2, 0, _active ? "Status: Running" : "Status: Stopped");
        AppendMenu(hMenu, 0, ID_TOGGLE, _active ? "Pause Keeping Awake" : "Resume Keeping Awake");
        // Timed pauses
        AppendMenu(hMenu, 0, ID_PAUSE5, LabelForPause(5));
        AppendMenu(hMenu, 0, ID_PAUSE15, LabelForPause(15));
        AppendMenu(hMenu, 0, ID_PAUSE30, LabelForPause(30));
        AppendMenu(hMenu, 0, ID_PAUSE60, LabelForPause(60));
        AppendMenu(hMenu, _autostart ? 0x8u : 0u, ID_AUTOSTART, "Start with Windows"); // 0x8 = MF_CHECKED
    AppendMenu(hMenu, 0, ID_ABOUT, "About...");
    AppendMenu(hMenu, _simulateKeypressMode ? 0x8u : 0u, ID_SIMKEY, "Simulate Shift+F15");
        AppendMenu(hMenu, _simulateMouse ? 0x8u : 0u, ID_MOUSE, "Simulate mouse movement (45 seconds)");
    AppendMenu(hMenu, 0x800, 0, string.Empty); // separator (MF_SEPARATOR)
        AppendMenu(hMenu, 0, ID_EXIT, "Exit");
        POINT p;
        GetCursorPos(out p);
        SetForegroundWindow(_hWnd);
        TrackPopupMenu(hMenu, TPM_RIGHTBUTTON, p.X, p.Y, 0, _hWnd, 0);
        DestroyMenu(hMenu);
    }

    private static string LabelForPause(int minutes)
    {
        if (_timedPause && _timedPauseEnd.HasValue)
        {
            int activeMinutes = (int)Math.Round((_timedPauseEnd.Value - DateTime.UtcNow).TotalMinutes);
            if (activeMinutes < 0) activeMinutes = 0;
            // If current timer matches this duration (within 1 min tolerance) label as Restart
            var total = (int)Math.Round((_timedPauseEnd.Value - (_timedPauseEnd.Value - TimeSpan.FromMinutes(minutes))).TotalMinutes);
            // Simplify: if remaining <= minutes && we are in timed pause of that original duration
            // We'll just show Restart for the one whose original length equals minutes AND currently paused
            // Keep a simpler heuristic: show "Restart X-Min Pause" for all while paused.
            if (_timedPause)
                return $"Restart {minutes}-Min Pause";
        }
        return $"Pause {minutes} Minutes";
    }

    private static void Quit()
    {
        KillTimer(_hWnd, 1);
        if (_sessionNotifications)
        {
            WTSUnRegisterSessionNotification(_hWnd);
            _sessionNotifications = false;
        }
        _active = false;
        ApplyExecutionState();
        RemoveTrayIcon();
    if (_iconActive != 0) { DestroyIcon(_iconActive); _iconActive = 0; }
    if (_iconPaused != 0) { DestroyIcon(_iconPaused); _iconPaused = 0; }
        SaveConfig();
        PostQuitMessage(0);
    }
    private static void PauseForMinutes(int minutes)
    {
        if (minutes <= 0) return;
        _timedPause = true;
        _active = false;
        _timedPauseEnd = DateTime.UtcNow + TimeSpan.FromMinutes(minutes);
        ApplyExecutionState();
        ModifyTrayIcon();
    }

    private static void ShowAbout()
    {
        string version;
        try { version = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "1.0.0"; } catch { version = "1.0.0"; }
        string msg = "Teine64\r\n" +
                     "Lightweight Windows tray utility to keep the system awake.\r\n" +
                     "Double-click icon to toggle; right-click for options.\r\n" +
                     "Pause 5 Minutes auto-resumes.\r\n\r" +
                     $"Version: {version}\r" +
                     "(c) 2025";
        MessageBox(_hWnd, msg, "About Teine64", 0x40);
    }

    private static int LOWORD(nint v) => (int)((ulong)v & 0xFFFF);

    // Extended NOTIFYICONDATA to support balloon notifications
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATA
    {
        public uint cbSize;
        public nint hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public nint hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint dwState; // unused
        public uint dwStateMask; // unused
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags;
        // We omit GUID + hBalloonIcon for brevity
    }

    private static void ShowBalloon(string title, string text)
    {
        try
        {
            NOTIFYICONDATA data = new()
            {
                cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATA>(),
                hWnd = _hWnd,
                uID = 1,
                uFlags = NIF_INFO | NIF_TIP | NIF_ICON,
                uCallbackMessage = _trayMsgId,
                hIcon = GetCurrentIcon(),
                szTip = BuildTooltip(),
                szInfo = text.Length > 250 ? text.Substring(0, 250) : text,
                szInfoTitle = title.Length > 63 ? title.Substring(0, 63) : title,
                dwInfoFlags = 0 // info
            };
            Shell_NotifyIcon(NIM_MODIFY, ref data);
        }
        catch { /* ignore */ }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WNDCLASS
    {
        public uint style;
        public nint lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public nint hInstance;
        public nint hIcon;
        public nint hCursor;
        public nint hbrBackground;
        [MarshalAs(UnmanagedType.LPStr)] public string lpszMenuName;
        [MarshalAs(UnmanagedType.LPStr)] public string lpszClassName;
    }
    private delegate nint WndProcDelegate(nint hWnd, uint msg, nint wParam, nint lParam);
    private static WndProcDelegate? _wndProcDelegate;

    // no thunk needed; delegate directly references WndProc

    // --- Icon creation (tea mug) ---
    private static nint GetCurrentIcon() => (_active ? _iconPaused : _iconActive) != 0 ? (_active ? _iconPaused : _iconActive) : LoadIcon(0, (nint)0x7F00);

    private static nint CreateTeaIcon(bool full)
    {
        // 16x16 32-bit DIB
        BITMAPV5HEADER bi = new BITMAPV5HEADER();
        bi.bV5Size = (uint)Marshal.SizeOf<BITMAPV5HEADER>();
        bi.bV5Width = 16;
        bi.bV5Height = 16; // bottom-up
        bi.bV5Planes = 1;
        bi.bV5BitCount = 32;
        bi.bV5Compression = 0; // BI_RGB
        nint hdc = GetDC(0);
        nint ppvBits;
        nint colorBmp = CreateDIBSection(hdc, ref bi, 0, out ppvBits, 0, 0);
        ReleaseDC(0, hdc);
        if (colorBmp == 0) return 0;
        // Fill pixels (BGRA)
        unsafe
        {
            uint* pixels = (uint*)ppvBits;
            for (int y = 0; y < 16; y++)
            {
                for (int x = 0; x < 16; x++)
                {
                    uint col = 0x00000000; // transparent
                    // Mug body outer wall
                    if (x >= 3 && x <= 11 && y >= 4 && y <= 12)
                        col = 0xFFD8D0C8; // ceramic
                    // Interior fill (tea) if full
                    if (full && x >= 4 && x <= 10 && y >=6 && y <=11)
                        col = 0xFF5A3015; // tea fill
                    // Tea surface line (only when full)
                    if (full && y == 6 && x >=4 && x <=10)
                        col = 0xFF4A2A10;
                    // Handle (right side)
                    if ((x == 12 && y >= 6 && y <= 10) || (x == 13 && y >= 7 && y <= 9))
                        col = 0xFFD8D0C8;
                    pixels[y * 16 + x] = col;
                }
            }
        }
        // Simple mask (all opaque -> zeros)
        nint maskBmp = CreateBitmap(16, 16, 1, 1, IntPtr.Zero);
        ICONINFO ii = new ICONINFO { fIcon = true, hbmColor = colorBmp, hbmMask = maskBmp };
        nint hIcon = CreateIconIndirect(ref ii);
        DeleteObject(colorBmp);
        DeleteObject(maskBmp);
        return hIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ICONINFO { public bool fIcon; public int xHotspot; public int yHotspot; public nint hbmMask; public nint hbmColor; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPV5HEADER
    {
        public uint bV5Size; public int bV5Width; public int bV5Height; public ushort bV5Planes; public ushort bV5BitCount; public uint bV5Compression; public uint bV5SizeImage; public int bV5XPelsPerMeter; public int bV5YPelsPerMeter; public uint bV5ClrUsed; public uint bV5ClrImportant; public uint bV5RedMask; public uint bV5GreenMask; public uint bV5BlueMask; public uint bV5AlphaMask; public uint bV5CSType; public uint bV5Endpoints_ciexyzRed; public uint bV5Endpoints_ciexyzGreen; public uint bV5Endpoints_ciexyzBlue; public uint bV5GammaRed; public uint bV5GammaGreen; public uint bV5GammaBlue; public uint bV5Intent; public uint bV5ProfileData; public uint bV5ProfileSize; public uint bV5Reserved;
    }

    [DllImport("gdi32.dll")] private static extern nint CreateDIBSection(nint hdc, ref BITMAPV5HEADER pbmi, uint iUsage, out nint ppvBits, nint hSection, uint dwOffset);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint hObject);
    [DllImport("gdi32.dll")] private static extern nint CreateBitmap(int nWidth, int nHeight, int cPlanes, int cBitsPerPel, nint lpvBits);
    [DllImport("user32.dll")] private static extern nint CreateIconIndirect(ref ICONINFO piconinfo);
    [DllImport("user32.dll")] private static extern nint GetDC(nint hWnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint hWnd, nint hDC);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(nint hIcon);

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public nint hWnd;
        public uint message;
        public nint wParam;
        public nint lParam;
        public uint time;
        public int pt_x;
        public int pt_y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X; public int Y; }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = false)]
    private static extern nint GetModuleHandle(string? lpModuleName);

    [DllImport("user32.dll", CharSet = CharSet.Ansi, SetLastError = false)]
    private static extern ushort RegisterClass(ref WNDCLASS lpWndClass);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "CreateWindowExW", SetLastError = true)]
    private static extern nint CreateWindowEx(uint exStyle, string lpClassName, string lpWindowName, uint dwStyle, int X, int Y, int nWidth, int nHeight, nint hWndParent, nint hMenu, nint hInstance, nint lpParam);

    [DllImport("user32.dll", SetLastError = true)] private static extern int GetMessage(out MSG lpMsg, nint hWnd, uint min, uint max);
    [DllImport("user32.dll", SetLastError = false)] private static extern bool TranslateMessage(ref MSG lpMsg);
    [DllImport("user32.dll", SetLastError = true)] private static extern nint DispatchMessage(ref MSG lpMsg);
    [DllImport("user32.dll", SetLastError = true)] private static extern nint DefWindowProc(nint hWnd, uint msg, nint wParam, nint lParam);
    [DllImport("user32.dll", SetLastError = false)] private static extern void PostQuitMessage(int code);
    [DllImport("user32.dll", SetLastError = true)] private static extern nint LoadIcon(nint hInstance, nint lpIconName);
    [DllImport("user32.dll", SetLastError = true)] private static extern nint CreatePopupMenu();
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool AppendMenu(nint hMenu, uint flags, int idNewItem, string text);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool DestroyMenu(nint hMenu);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SetForegroundWindow(nint hWnd);
    [DllImport("user32.dll", SetLastError = true)] private static extern int TrackPopupMenu(nint hMenu, int flags, int x, int y, int r, nint hWnd, nint rect);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern int MessageBox(nint hWnd, string text, string caption, uint type);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool Shell_NotifyIcon(int dwMessage, ref NOTIFYICONDATA lpdata);

    [DllImport("kernel32.dll", SetLastError = false)] private static extern uint SetThreadExecutionState(uint esFlags);
    [DllImport("user32.dll", SetLastError = true)] private static extern nuint SetTimer(nint hWnd, nuint id, uint interval, nint callback);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool KillTimer(nint hWnd, nuint id);
    [DllImport("wtsapi32.dll", SetLastError = true)] private static extern bool WTSRegisterSessionNotification(nint hWnd, uint flags);
    [DllImport("wtsapi32.dll", SetLastError = true)] private static extern bool WTSUnRegisterSessionNotification(nint hWnd);

    private static void ToggleAutostart()
    {
        try
        {
            StartupRegistration.SetEnabled(!_autostart,
                Environment.ProcessPath ?? throw new InvalidOperationException("Cannot locate the application executable."));
            _autostart = StartupRegistration.IsEnabled;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            ReportError("Could not change autostart: " + ex.Message);
        }
    }

    private static void ReportError(string message) => MessageBox(_hWnd, message, "Teine64", 0x10);

    // Config persistence
    private static string ConfigDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Teine64");
    private static string ConfigPath => Path.Combine(ConfigDir, "config.ini");

    private static void LoadConfig()
    {
        try
        {
            if (!File.Exists(ConfigPath)) { _active = true; return; }
            foreach (var line in File.ReadAllLines(ConfigPath))
            {
                var t = line.Trim();
                if (t.StartsWith("active=", StringComparison.OrdinalIgnoreCase)) _active = t.EndsWith("1");
                else if (t.StartsWith("simkey=", StringComparison.OrdinalIgnoreCase)) _simulateKeypressMode = t.EndsWith("1");
                else if (t.StartsWith("mouse=", StringComparison.OrdinalIgnoreCase)) _simulateMouse = t.EndsWith("1");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ReportError("Could not load settings: " + ex.Message);
        }
    }

    private static void SaveConfig()
    {
        try
        {
            Directory.CreateDirectory(ConfigDir);
            // Always persist active=1 so default startup state is Running unless overridden by --paused
            File.WriteAllText(ConfigPath, $"active=1\nsimkey={(_simulateKeypressMode ? 1 : 0)}\nmouse={(_simulateMouse ? 1 : 0)}\n");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ReportError("Could not save settings: " + ex.Message);
        }
    }
}