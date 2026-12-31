using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Pickle;

[StructLayout(LayoutKind.Sequential)]
public struct PxRect
{
    public int Left, Top, Right, Bottom;
    public readonly int Width => Right - Left;
    public readonly int Height => Bottom - Top;
}

internal static class Native
{
    public const int WM_HOTKEY = 0x0312;
    public const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_SHIFT = 0x4, MOD_WIN = 0x8, MOD_NOREPEAT = 0x4000;

    // Being told when the window in front, or its title, changes. Nothing is polled.
    public delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int obj, int child, uint thread, uint time);
    [DllImport("user32.dll")] public static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc proc, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] public static extern bool UnhookWinEvent(IntPtr hook);

    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hwnd, int how);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, StringBuilder text, int max);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hwnd, out PxRect rect);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] public static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] public static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);
    [DllImport("user32.dll")] public static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);
    [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);
    [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint vk);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hwnd, int id);

    public delegate bool EnumProc(IntPtr hwnd, IntPtr extra);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc proc, IntPtr extra);
    [DllImport("user32.dll")] public static extern bool EnumChildWindows(IntPtr parent, EnumProc proc, IntPtr extra);

    public static string TitleOf(IntPtr hwnd) { var sb = new StringBuilder(1024); GetWindowText(hwnd, sb, sb.Capacity); return sb.ToString(); }
    public static string ClassOf(IntPtr hwnd) { var sb = new StringBuilder(256); GetClassName(hwnd, sb, sb.Capacity); return sb.ToString(); }

    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint processId);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int size);

    /// <summary>The program a window belongs to. Store apps sit in a frame owned by another process, so look inside it.</summary>
    public static string PathOf(IntPtr hwnd)
    {
        GetWindowThreadProcessId(hwnd, out var pid);
        var path = PathOf(pid);
        if (!path.EndsWith("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase)) return path;
        var inside = "";
        EnumChildWindows(hwnd, (h, _) =>
        {
            GetWindowThreadProcessId(h, out var p);
            if (p == pid || p == 0) return true;
            inside = PathOf(p);
            return inside.Length == 0;
        }, IntPtr.Zero);
        return inside.Length > 0 ? inside : path;
    }

    private static string PathOf(uint pid)
    {
        var handle = pid == 0 ? IntPtr.Zero : OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, pid);
        if (handle == IntPtr.Zero) return "";
        try { var sb = new StringBuilder(1024); var size = sb.Capacity; return QueryFullProcessImageName(handle, 0, sb, ref size) ? sb.ToString() : ""; }
        finally { CloseHandle(handle); }
    }

    // Screens

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO { public int cbSize; public PxRect rcMonitor, rcWork; public uint dwFlags; }
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);

    public static (PxRect Whole, PxRect Work, double Scale) ScreenOf(IntPtr hwnd)
    {
        var monitor = MonitorFromWindow(hwnd, 1 /* the main one if there's no window */);
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        GetMonitorInfo(monitor, ref info);
        return (info.rcMonitor, info.rcWork, GetDpiForMonitor(monitor, 0, out var x, out _) == 0 ? x / 96.0 : 1);
    }

    /// <summary>True for a full-screen video, game or presentation, where the bead would be in the way.</summary>
    public static bool FillsScreen(IntPtr hwnd)
    {
        if (SHQueryUserNotificationState(out var s) == 0 && s is 3 or 4) return true;
        if (hwnd == IntPtr.Zero || ClassOf(hwnd) is "Progman" or "WorkerW" || !GetWindowRect(hwnd, out var r)) return false;
        var whole = ScreenOf(hwnd).Whole;
        // A maximised window keeps its caption; a full-screen one drops it.
        return r.Left <= whole.Left && r.Top <= whole.Top && r.Right >= whole.Right && r.Bottom >= whole.Bottom && (GetWindowLongPtr(hwnd, -16).ToInt64() & 0x00C00000) != 0x00C00000;
    }
}
