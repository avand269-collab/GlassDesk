using System.Runtime.InteropServices;

namespace GlassDesk.Interop;

public sealed record MonitorInfo(
    nint Handle,
    string DeviceName,
    bool IsPrimary,
    Native.RECT Bounds,
    Native.RECT WorkArea,
    double DpiScale)
{
    public int Width => Bounds.Right - Bounds.Left;
    public int Height => Bounds.Bottom - Bounds.Top;
}

/// <summary>Monitore in physischen Pixeln samt DPI-Faktor (Per-Monitor-DPI v2).</summary>
public static class Monitors
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MONITORINFOEX
    {
        public int cbSize;
        public Native.RECT rcMonitor;
        public Native.RECT rcWork;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice;
    }

    private delegate bool MonitorEnumProc(nint hMonitor, nint hdc, ref Native.RECT rect, nint data);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(nint hdc, nint clip, MonitorEnumProc proc, nint data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfo(nint hMonitor, ref MONITORINFOEX info);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(nint hMonitor, int type, out uint dpiX, out uint dpiY);

    [DllImport("user32.dll")]
    private static extern nint MonitorFromWindow(nint hwnd, uint flags);

    public static IReadOnlyList<MonitorInfo> All()
    {
        var list = new List<MonitorInfo>();
        EnumDisplayMonitors(0, 0, (nint h, nint _, ref Native.RECT _, nint _) =>
        {
            var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
            if (GetMonitorInfo(h, ref mi))
            {
                double scale = GetDpiForMonitor(h, 0, out uint dpi, out _) == 0 ? dpi / 96.0 : 1.0;
                list.Add(new MonitorInfo(h, mi.szDevice, (mi.dwFlags & 1) != 0, mi.rcMonitor, mi.rcWork, scale));
            }
            return true;
        }, 0);
        // Hauptmonitor zuerst, dann von links nach rechts.
        return list.OrderByDescending(m => m.IsPrimary).ThenBy(m => m.Bounds.Left).ToList();
    }

    public static nint FromWindow(nint hwnd) => MonitorFromWindow(hwnd, 2 /* MONITOR_DEFAULTTONEAREST */);

    /// <summary>Monitor- und Arbeitsbereich (ohne Menüleiste/Dock/Taskleiste) des Monitors eines Fensters.</summary>
    public static (Native.RECT monitor, Native.RECT work)? AreasFor(nint hwnd)
    {
        var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
        return GetMonitorInfo(FromWindow(hwnd), ref mi) ? (mi.rcMonitor, mi.rcWork) : null;
    }
}
