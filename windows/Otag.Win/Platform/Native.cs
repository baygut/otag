using System.Runtime.InteropServices;
using System.Text;

namespace Otag.Win;

/// <summary>The calls into Windows, as its headers have them. Places are in real pixels.</summary>
internal static partial class Native
{
    [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left, Top, Right, Bottom; public readonly Box Box => new(Left, Top, Right - Left, Bottom - Top); }
    [StructLayout(LayoutKind.Sequential)] public struct Pixel { public int X, Y; }

    // MARK: Input

    [StructLayout(LayoutKind.Sequential)] public struct MouseInput { public int Dx, Dy; public int Data; public uint Flags, Time; public nuint Extra; }
    [StructLayout(LayoutKind.Sequential)] public struct KeyInput { public ushort Key, Scan; public uint Flags, Time; public nuint Extra; }
    [StructLayout(LayoutKind.Explicit)] public struct InputData { [FieldOffset(0)] public MouseInput Mouse; [FieldOffset(0)] public KeyInput Key; }
    [StructLayout(LayoutKind.Sequential)] public struct Input { public uint Type; public InputData Data; }

    public const uint TypeMouse = 0, TypeKey = 1;
    public const uint MouseMove = 0x0001, LeftDown = 0x0002, LeftUp = 0x0004, RightDown = 0x0008, RightUp = 0x0010, WheelTurn = 0x0800, AllScreens = 0x4000, Absolute = 0x8000;
    public const uint GreyKey = 0x0001, KeyUp = 0x0002, Unicode = 0x0004;

    [LibraryImport("user32.dll", SetLastError = true)] public static unsafe partial uint SendInput(uint count, Input* inputs, int size);
    [LibraryImport("user32.dll")] public static partial uint MapVirtualKeyW(uint code, uint kind);
    [LibraryImport("user32.dll")] public static partial short VkKeyScanExW(ushort sign, nint layout);
    [LibraryImport("user32.dll")] public static partial nint GetKeyboardLayout(uint thread);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool GetCursorPos(out Pixel at);
    [LibraryImport("user32.dll")] public static partial int GetSystemMetrics(int index);
    [LibraryImport("user32.dll")] public static partial uint GetClipboardSequenceNumber();

    // MARK: Windows

    public delegate bool OnWindow(nint window, nint data);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static extern bool EnumWindows(OnWindow each, nint data);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static extern bool EnumChildWindows(nint parent, OnWindow each, nint data);
    [LibraryImport("user32.dll")] public static partial nint GetForegroundWindow();
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool SetForegroundWindow(nint window);
    [LibraryImport("user32.dll")] public static partial uint GetWindowThreadProcessId(nint window, out int process);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool IsWindowVisible(nint window);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool IsIconic(nint window);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool IsZoomed(nint window);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool ShowWindow(nint window, int how);
    [LibraryImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool SetWindowPos(nint window, nint after, int x, int y, int w, int h, uint flags);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool GetWindowRect(nint window, out Rect rect);
    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] public static partial nint GetWindowLong(nint window, int index);
    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] public static partial nint SetWindowLong(nint window, int index, nint value);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(nint window, StringBuilder text, int most);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(nint window, StringBuilder text, int most);
    [LibraryImport("dwmapi.dll")] public static partial int DwmGetWindowAttribute(nint window, int attribute, out Rect value, int size);
    [LibraryImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")] public static partial int DwmGetWindowNumber(nint window, int attribute, out int value, int size);
    [LibraryImport("user32.dll")] public static partial int GetDpiForWindow(nint window);

    public const int ExStyle = -20;
    public const long ToolWindow = 0x80, Transparent = 0x20, NoActivate = 0x08000000, AppWindow = 0x40000;
    public const uint NoSize = 0x1, NoMove = 0x2, NoZOrder = 0x4, NoActivation = 0x10, Asynchronous = 0x4000;
    public const int Maximize = 3, Minimize = 6, Restore = 9;
    public static readonly nint TopMost = -1;

    public static string Title(nint window) { var text = new StringBuilder(512); GetWindowTextW(window, text, text.Capacity); return text.ToString(); }
    public static string Class(nint window) { var text = new StringBuilder(256); GetClassNameW(window, text, text.Capacity); return text.ToString(); }

    public static void AddExStyle(nint window, long add, long remove = 0) => SetWindowLong(window, ExStyle, (nint)((GetWindowLong(window, ExStyle) | add) & ~remove));

    // MARK: Screens

    [StructLayout(LayoutKind.Sequential)] public struct MonitorInfo { public int Size; public Rect Monitor, Work; public uint Flags; }
    public delegate bool OnMonitor(nint monitor, nint context, nint rect, nint data);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static extern bool EnumDisplayMonitors(nint context, nint clip, OnMonitor each, nint data);
    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [LibraryImport("shcore.dll")] public static partial int GetDpiForMonitor(nint monitor, int kind, out uint x, out uint y);

    /// <summary>One screen: all of it, the part without the taskbar, and how many pixels a WPF unit has there.</summary>
    public sealed record Screen(Box All, Box Work, bool IsMain, double Scale);

    public static List<Screen> Screens()
    {
        List<Screen> all = [];
        EnumDisplayMonitors(0, 0, (monitor, _, _, _) =>
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (GetMonitorInfo(monitor, ref info))
                all.Add(new(info.Monitor.Box, info.Work.Box, (info.Flags & 1) != 0, GetDpiForMonitor(monitor, 0, out var dpi, out _) == 0 ? dpi / 96.0 : 1));
            return true;
        }, 0);
        return [.. all.OrderByDescending(s => s.IsMain)];
    }

    // MARK: Pictures

    [LibraryImport("user32.dll")] public static partial nint GetDC(nint window);
    [LibraryImport("user32.dll")] public static partial int ReleaseDC(nint window, nint context);
    [LibraryImport("gdi32.dll")] public static partial nint CreateCompatibleDC(nint context);
    [LibraryImport("gdi32.dll")] public static partial nint CreateCompatibleBitmap(nint context, int w, int h);
    [LibraryImport("gdi32.dll")] public static partial nint SelectObject(nint context, nint thing);
    [LibraryImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool BitBlt(nint to, int x, int y, int w, int h, nint from, int fromX, int fromY, uint how);
    [LibraryImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool DeleteObject(nint thing);
    [LibraryImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool DeleteDC(nint context);

    // MARK: Processes

    [LibraryImport("kernel32.dll")] public static partial nint OpenProcess(uint rights, [MarshalAs(UnmanagedType.Bool)] bool inherit, int id);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool CloseHandle(nint handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool QueryFullProcessImageNameW(nint process, uint flags, StringBuilder name, ref int size);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern int GetApplicationUserModelId(nint process, ref int length, StringBuilder id);

    /// <summary>The program of a process and, for a Store app, its id. Works for processes with more rights too.</summary>
    public static (string File, string ModelId) Program(int process)
    {
        var handle = OpenProcess(0x1000, false, process); // Only to ask about it.
        if (handle == 0) return ("", "");
        try
        {
            var file = new StringBuilder(1024);
            var size = file.Capacity;
            if (!QueryFullProcessImageNameW(handle, 0, file, ref size)) file.Clear();
            var id = new StringBuilder(256);
            var length = id.Capacity;
            return (file.ToString(), GetApplicationUserModelId(handle, ref length, id) == 0 ? id.ToString() : "");
        }
        finally { CloseHandle(handle); }
    }

    // MARK: Hot key and hooks

    [LibraryImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool RegisterHotKey(nint window, int id, uint held, uint key);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool UnregisterHotKey(nint window, int id);
    public delegate nint Hook(int code, nint kind, nint data);
    [DllImport("user32.dll", SetLastError = true)] public static extern nint SetWindowsHookExW(int kind, Hook hook, nint module, uint thread);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool UnhookWindowsHookEx(nint hook);
    [LibraryImport("user32.dll")] public static partial nint CallNextHookEx(nint hook, int code, nint kind, nint data);
    [LibraryImport("kernel32.dll", EntryPoint = "GetModuleHandleW")] public static partial nint GetModuleHandle(nint name);
    [StructLayout(LayoutKind.Sequential)] public struct KeyHook { public uint Key, Scan, Flags, Time; public nuint Extra; }
    [StructLayout(LayoutKind.Sequential)] public struct MouseHook { public Pixel At; public uint Data, Flags, Time; public nuint Extra; }
}
