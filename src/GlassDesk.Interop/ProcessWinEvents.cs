using System.Runtime.InteropServices;

namespace GlassDesk.Interop;

/// <summary>
/// Meldet Bewegungen der Fenster EINES Programms (außerhalb des Programms, ohne Code darin zu laden).
/// Nur für das gerade aktive Programm, damit das System nicht unnötig belastet wird.
/// </summary>
public sealed class ProcessWinEvents : IDisposable
{
    private const uint EVENT_OBJECT_LOCATIONCHANGE = 0x800B, WINEVENT_OUTOFCONTEXT = 0;
    private delegate void WinEventProc(nint hook, uint eventType, nint hwnd, int idObject, int idChild, uint thread, uint time);
    [DllImport("user32.dll")] private static extern nint SetWinEventHook(uint min, uint max, nint module, WinEventProc proc, uint pid, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(nint hook);

    private readonly WinEventProc _proc;
    private nint _hook;

    public ProcessWinEvents(uint processId, Action<nint> windowMoved)
    {
        _proc = (_, _, hwnd, obj, _, _, _) => { if (obj == 0 && hwnd != 0) windowMoved(hwnd); };
        _hook = SetWinEventHook(EVENT_OBJECT_LOCATIONCHANGE, EVENT_OBJECT_LOCATIONCHANGE, 0, _proc, processId, 0, WINEVENT_OUTOFCONTEXT);
    }

    public void Dispose()
    {
        if (_hook != 0) UnhookWinEvent(_hook);
        _hook = 0;
    }
}

/// <summary>Kleine Fenster-Hilfen für fremde Fenster (nur lesen und verschieben).</summary>
public static class ForeignWindow
{
    [DllImport("user32.dll")] private static extern int GetWindowLong(nint hwnd, int index);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint hwnd, int attr, out Native.RECT value, int size);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint hwnd);
    private const int GWL_STYLE = -16, DWMWA_CAPTION_BUTTON_BOUNDS = 5;
    public const int WS_CAPTION = 0x00C00000, WS_SYSMENU = 0x00080000, WS_THICKFRAME = 0x00040000;

    public static int Style(nint hwnd) => GetWindowLong(hwnd, GWL_STYLE);
    public static bool Has(nint hwnd, int style) => (Style(hwnd) & style) == style;
    public static double Scale(nint hwnd) { uint d = GetDpiForWindow(hwnd); return d == 0 ? 1 : d / 96.0; }

    /// <summary>Lage der Windows-Fensterknöpfe (relativ zum Fenster) – fehlt bei Fenstern mit eigener Titelleiste.</summary>
    public static Native.RECT? CaptionButtons(nint hwnd) =>
        DwmGetWindowAttribute(hwnd, DWMWA_CAPTION_BUTTON_BOUNDS, out var r, Marshal.SizeOf<Native.RECT>()) == 0 && r.Bottom > r.Top ? r : null;

    /// <summary>Sichtbarer Fensterrahmen ohne die unsichtbaren Ränder zum Größe-Ändern.</summary>
    public static Native.RECT? VisibleBounds(nint hwnd) =>
        DwmGetWindowAttribute(hwnd, 9 /* DWMWA_EXTENDED_FRAME_BOUNDS */, out var r, Marshal.SizeOf<Native.RECT>()) == 0 && r.Right > r.Left ? r : null;

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [DllImport("user32.dll")] private static extern bool ClientToScreen(nint hwnd, ref POINT p);

    /// <summary>Oberkante des Inhaltsbereichs auf dem Bildschirm.</summary>
    public static int? ClientTop(nint hwnd)
    {
        var p = new POINT();
        return ClientToScreen(hwnd, ref p) ? p.Y : null;
    }
}
