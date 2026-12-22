using System.Runtime.InteropServices;

namespace GlassDesk.Interop;

/// <summary>Zugriff auf die Windows-Taskleiste(n). Es werden nur Sichtbarkeit und der
/// Benutzer-Schalter "Automatisch ausblenden" verändert – beides jederzeit umkehrbar.</summary>
public static class Taskbar
{
    private const int SW_HIDE = 0;
    private const int SW_SHOWNA = 8;
    private const uint ABM_GETSTATE = 4;
    private const uint ABM_SETSTATE = 10;
    private const int ABS_AUTOHIDE = 1;

    public static IReadOnlyList<nint> FindTaskbars()
    {
        // Gezielt nach den beiden Klassen fragen: das läuft regelmäßig, alle Fenster durchzugehen wäre viel teurer
        var list = new List<nint>();
        foreach (var cls in new[] { "Shell_TrayWnd", "Shell_SecondaryTrayWnd" })
            for (nint h = FindWindowEx(0, 0, cls, null); h != 0; h = FindWindowEx(0, h, cls, null)) list.Add(h);
        return list;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindowEx(nint parent, nint after, string? cls, string? title);

    /// <returns>Anzahl der Taskleisten, die danach im gewünschten Zustand sind, und Gesamtzahl.</returns>
    public static (int ok, int total) SetVisible(bool visible)
    {
        var bars = FindTaskbars();
        int ok = 0;
        foreach (var h in bars)
        {
            Native.ShowWindow(h, visible ? SW_SHOWNA : SW_HIDE);
            if (Native.IsWindowVisible(h) == visible) ok++;
        }
        return (ok, bars.Count);
    }

    public static bool GetAutoHide()
    {
        var d = new Native.APPBARDATA { cbSize = (uint)Marshal.SizeOf<Native.APPBARDATA>() };
        var state = (long)Native.SHAppBarMessage(ABM_GETSTATE, ref d);
        return (state & ABS_AUTOHIDE) != 0;
    }

    public static bool SetAutoHide(bool on)
    {
        var tray = Native.FindWindow("Shell_TrayWnd", null);
        if (tray == 0) return false;
        var d = new Native.APPBARDATA
        {
            cbSize = (uint)Marshal.SizeOf<Native.APPBARDATA>(),
            hWnd = tray,
            lParam = on ? ABS_AUTOHIDE : 0,
        };
        Native.SHAppBarMessage(ABM_SETSTATE, ref d);
        return GetAutoHide() == on;
    }
}
