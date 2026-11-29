using System.Runtime.InteropServices;

namespace GlassDesk.Interop;

public enum AppBarEdge { Left = 0, Top = 1, Right = 2, Bottom = 3 }

/// <summary>
/// Meldet ein Fenster als Bildschirmleiste an (wie die Taskleiste). Windows reserviert
/// dann den Platz, d. h. maximierte Fenster überdecken Menüleiste und Dock nicht.
/// </summary>
public sealed class AppBar : IDisposable
{
    private const uint ABM_NEW = 0, ABM_REMOVE = 1, ABM_QUERYPOS = 2, ABM_SETPOS = 3;
    public const int ABN_POSCHANGED = 1, ABN_FULLSCREENAPP = 2;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string name);

    private readonly nint _hwnd;
    private bool _registered;

    public uint CallbackMessage { get; }
    public AppBarEdge Edge { get; }
    public Native.RECT Reserved { get; private set; }

    public AppBar(nint hwnd, AppBarEdge edge)
    {
        _hwnd = hwnd;
        Edge = edge;
        CallbackMessage = RegisterWindowMessage("GlassDeskAppBarMessage");
        var d = Data();
        d.uCallbackMessage = CallbackMessage;
        _registered = Native.SHAppBarMessage(ABM_NEW, ref d) != 0;
    }

    public bool IsRegistered => _registered;

    /// <summary>Reserviert einen Streifen der Dicke <paramref name="thicknessPx"/> am Rand des Monitors.</summary>
    public Native.RECT Reserve(Native.RECT monitor, int thicknessPx)
    {
        if (!_registered) return default;
        var d = Data();
        d.rc = monitor;
        switch (Edge)
        {
            case AppBarEdge.Top: d.rc.Bottom = d.rc.Top + thicknessPx; break;
            case AppBarEdge.Bottom: d.rc.Top = d.rc.Bottom - thicknessPx; break;
            case AppBarEdge.Left: d.rc.Right = d.rc.Left + thicknessPx; break;
            case AppBarEdge.Right: d.rc.Left = d.rc.Right - thicknessPx; break;
        }
        Native.SHAppBarMessage(ABM_QUERYPOS, ref d);
        // Windows kann das Rechteck verschieben (andere Leisten); Dicke wiederherstellen.
        switch (Edge)
        {
            case AppBarEdge.Top: d.rc.Bottom = d.rc.Top + thicknessPx; break;
            case AppBarEdge.Bottom: d.rc.Top = d.rc.Bottom - thicknessPx; break;
            case AppBarEdge.Left: d.rc.Right = d.rc.Left + thicknessPx; break;
            case AppBarEdge.Right: d.rc.Left = d.rc.Right - thicknessPx; break;
        }
        Native.SHAppBarMessage(ABM_SETPOS, ref d);
        Reserved = d.rc;
        return d.rc;
    }

    private Native.APPBARDATA Data() => new()
    {
        cbSize = (uint)Marshal.SizeOf<Native.APPBARDATA>(),
        hWnd = _hwnd,
        uEdge = (uint)Edge,
    };

    public void Dispose()
    {
        if (!_registered) return;
        var d = Data();
        Native.SHAppBarMessage(ABM_REMOVE, ref d);
        _registered = false;
    }
}
