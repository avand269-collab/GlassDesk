using System.Runtime.InteropServices;
using System.Text;

namespace GlassDesk.Interop;

/// <summary>Funktionen rund um fremde Programmfenster (finden, aktivieren, minimieren, schließen).</summary>
public static class Win
{
    public const int SW_HIDE = 0, SW_SHOWNORMAL = 1, SW_SHOWMINIMIZED = 2, SW_MAXIMIZE = 3, SW_SHOWNOACTIVATE = 4,
        SW_SHOW = 5, SW_MINIMIZE = 6, SW_RESTORE = 9;
    public static readonly nint HWND_BOTTOM = 1, HWND_TOPMOST = -1, HWND_NOTOPMOST = -2;
    public const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10,
        SWP_SHOWWINDOW = 0x40, SWP_NOOWNERZORDER = 0x200;
    private const int GWL_STYLE = -16, GWL_EXSTYLE = -20;
    private const long WS_EX_TOOLWINDOW = 0x80, WS_EX_APPWINDOW = 0x40000, WS_EX_NOACTIVATE = 0x08000000;
    private const long WS_VISIBLE = 0x10000000, WS_CHILD = 0x40000000;
    private const uint GW_OWNER = 4;
    private const int DWMWA_CLOAKED = 14;
    private const uint WM_CLOSE = 0x0010;

    [StructLayout(LayoutKind.Sequential)]
    public struct WINDOWPOS
    {
        public nint hwnd, hwndInsertAfter;
        public int x, y, cx, cy;
        public uint flags;
    }

    [DllImport("user32.dll")] public static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] public static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")] public static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")] public static extern bool IsZoomed(nint hwnd);
    [DllImport("user32.dll")] public static extern bool IsWindow(nint hwnd);
    [DllImport("user32.dll")] public static extern nint GetWindow(nint hwnd, uint cmd);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(nint hwnd, StringBuilder sb, int max);
    [DllImport("user32.dll")] private static extern int GetWindowTextLength(nint hwnd);
    [DllImport("user32.dll")] public static extern bool PostMessage(nint hwnd, uint msg, nint w, nint l);
    [DllImport("user32.dll")] public static extern bool LockWorkStation();
    [DllImport("user32.dll")] public static extern bool BringWindowToTop(nint hwnd);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(nint hwnd, out Native.RECT rect);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    /// <summary>Ist gerade eine Maustaste gedrückt (z. B. weil ein Fenster gezogen wird)?</summary>
    public static bool MouseButtonDown => ((GetAsyncKeyState(1) | GetAsyncKeyState(2)) & 0x8000) != 0;
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint hwnd, int attr, out int value, int size);
    [DllImport("kernel32.dll")] private static extern nint OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(nint h, int flags, StringBuilder sb, ref int size);
    [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, nint extra);

    public static string GetTitle(nint hwnd)
    {
        int len = GetWindowTextLength(hwnd);
        if (len <= 0) return string.Empty;
        var sb = new StringBuilder(len + 1);
        GetWindowText(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    public static uint GetProcessId(nint hwnd)
    {
        GetWindowThreadProcessId(hwnd, out uint pid);
        return pid;
    }

    public static string? GetProcessPath(uint pid)
    {
        nint h = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, pid);
        if (h == 0) return null;
        try
        {
            var sb = new StringBuilder(1024);
            int size = sb.Capacity;
            return QueryFullProcessImageName(h, 0, sb, ref size) ? sb.ToString(0, size) : null;
        }
        finally { CloseHandle(h); }
    }

    public static bool IsCloaked(nint hwnd) =>
        DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int c, sizeof(int)) == 0 && c != 0;

    /// <summary>Fenster, das in Alt+Tab bzw. im Dock erscheinen soll.</summary>
    public static bool IsAppWindow(nint hwnd)
    {
        long style = Native.GetWindowLongPtr(hwnd, GWL_STYLE);
        if ((style & WS_VISIBLE) == 0 || (style & WS_CHILD) != 0) return false;
        long ex = Native.GetWindowLongPtr(hwnd, GWL_EXSTYLE);
        if ((ex & WS_EX_TOOLWINDOW) != 0) return false;
        if ((ex & WS_EX_NOACTIVATE) != 0 && (ex & WS_EX_APPWINDOW) == 0) return false;
        if (GetWindow(hwnd, GW_OWNER) != 0 && (ex & WS_EX_APPWINDOW) == 0) return false;
        if (IsCloaked(hwnd)) return false;
        if (GetWindowTextLength(hwnd) == 0) return false;
        var cls = Native.GetClassName(hwnd);
        if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Windows.UI.Core.CoreWindow") return false;
        return true;
    }

    public static List<nint> EnumAppWindows()
    {
        var list = new List<nint>();
        Native.EnumWindows((h, _) => { if (IsAppWindow(h)) list.Add(h); return true; }, 0);
        return list;
    }

    /// <summary>Deckt das Fenster den ganzen Monitor ab (Spiel, Film, F11)? Maximierte Fenster zählen nicht.</summary>
    public static bool IsFullscreenOn(nint hwnd, Native.RECT monitor)
    {
        if (hwnd == 0 || !GetWindowRect(hwnd, out var r) || IsIconic(hwnd)) return false;
        var cls = Native.GetClassName(hwnd);
        if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return false;
        return r.Left <= monitor.Left && r.Top <= monitor.Top && r.Right >= monitor.Right && r.Bottom >= monitor.Bottom;
    }

    /// <summary>Bringt ein Fenster nach vorne (stellt es bei Bedarf wieder her).</summary>
    public static void Activate(nint hwnd)
    {
        if (IsIconic(hwnd)) Native.ShowWindow(hwnd, SW_RESTORE);
        if (!SetForegroundWindow(hwnd))
        {
            // Windows erlaubt den Fokuswechsel nur nach einer Eingabe – ein Alt-Tastendruck genügt.
            keybd_event(0x12, 0, 0, 0);
            keybd_event(0x12, 0, 2, 0);
            SetForegroundWindow(hwnd);
        }
        BringWindowToTop(hwnd);
    }

    public static void Minimize(nint hwnd) => Native.ShowWindow(hwnd, SW_MINIMIZE);
    public static void ToggleMaximize(nint hwnd) => Native.ShowWindow(hwnd, IsZoomed(hwnd) ? SW_RESTORE : SW_MAXIMIZE);
    /// <summary>Bittet das Fenster höflich, sich zu schließen (wie ein Klick auf X).</summary>
    public static void RequestClose(nint hwnd) => PostMessage(hwnd, WM_CLOSE, 0, 0);

    /// <summary>Drückt eine Tastenkombination (z. B. Win+A für die Windows-Schnelleinstellungen).</summary>
    public static void SendKeys(params byte[] keys)
    {
        foreach (var k in keys) keybd_event(k, 0, 0, 0);
        for (int i = keys.Length - 1; i >= 0; i--) keybd_event(keys[i], 0, 2, 0);
    }
}
