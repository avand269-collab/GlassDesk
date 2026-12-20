using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace GlassDesk.Interop;

/// <summary>
/// Die Symbol-Ansicht des Windows-Schreibtischs nur ausblenden bzw. wieder einblenden (ShowWindow).
/// Die Windows-Einstellung „Desktopsymbole anzeigen“ wird dabei nicht verändert, und nach einem
/// Explorer-Neustart sind die Symbole ohnehin wieder da.
/// </summary>
public static class DesktopIcons
{
    private delegate bool EnumProc(nint hwnd, nint lParam);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc cb, nint lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindowEx(nint parent, nint after, string? cls, string? title);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint hwnd, int cmd);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint hwnd, StringBuilder s, int n);

    /// <summary>Die Liste mit den Windows-Desktopsymbolen (liegt je nach Windows-Version unter Progman oder einem WorkerW).</summary>
    private static nint ListView()
    {
        nint found = 0;
        EnumWindows((h, _) =>
        {
            var sb = new StringBuilder(32);
            GetClassName(h, sb, 32);
            var cls = sb.ToString();
            if (cls is not ("Progman" or "WorkerW")) return true;
            var view = FindWindowEx(h, 0, "SHELLDLL_DefView", null);
            if (view == 0) return true;
            found = FindWindowEx(view, 0, "SysListView32", null);
            return found == 0;
        }, 0);
        return found;
    }

    public static bool IsVisible() { var lv = ListView(); return lv != 0 && IsWindowVisible(lv); }

    public static bool SetVisible(bool visible)
    {
        var lv = ListView();
        if (lv == 0) return false;
        ShowWindow(lv, visible ? 5 /*SW_SHOW*/ : 0 /*SW_HIDE*/);
        return true;
    }

    /// <summary>Hat der Nutzer in Windows „Desktopsymbole anzeigen“ eingeschaltet? (Standard: ja)</summary>
    public static bool WindowsWantsIcons()
    {
        try { return Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced")?.GetValue("HideIcons") is not int v || v == 0; }
        catch (Exception) { return true; }
    }
}
