using System.Windows;
using System.Windows.Interop;
using GlassDesk.Interop;

namespace GlassDesk.App.Shell;

/// <summary>Gemeinsame Basis für Desktop, Menüleiste und Dock: rahmenlos, nicht in Alt+Tab,
/// exakt in physischen Pixeln auf einem bestimmten Monitor platziert.</summary>
public class ShellWindow : Window
{
    public MonitorInfo Monitor { get; private set; }
    public nint Handle { get; private set; }
    protected HwndSource? Source { get; private set; }
    private Native.RECT _targetPx;
    private nint _insertAfter;

    public ShellWindow(MonitorInfo monitor)
    {
        Monitor = monitor;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        UseLayoutRounding = true;
    }

    protected bool NoActivate { get; set; }

    /// <summary>Ein-/Ausblenden, ohne das Fenster zu schließen (Vollbild, Startmenü).</summary>
    public void SetShellVisible(bool visible)
    {
        var v = visible ? Visibility.Visible : Visibility.Hidden;
        if (Visibility != v) Visibility = v;
    }

    /// <summary>Stellt sicher, dass Leisten über normalen Fenstern bleiben.</summary>
    public void RaiseTopmost()
    {
        if (Handle != 0 && Visibility == Visibility.Visible)
            Win.SetWindowPos(Handle, Win.HWND_TOPMOST, 0, 0, 0, 0, Win.SWP_NOMOVE | Win.SWP_NOSIZE | Win.SWP_NOACTIVATE);
    }

    /// <summary>Setzt Position/Größe in Pixeln (vor oder nach dem Anzeigen).</summary>
    public void Place(Native.RECT px, nint insertAfter)
    {
        _targetPx = px;
        _insertAfter = insertAfter;
        double s = Monitor.DpiScale;
        Left = px.Left / s;
        Top = px.Top / s;
        Width = (px.Right - px.Left) / s;
        Height = (px.Bottom - px.Top) / s;
        ApplyPlacement();
    }

    private void ApplyPlacement()
    {
        if (Handle == 0 || _targetPx.Right == _targetPx.Left) return;
        uint flags = Win.SWP_NOACTIVATE | (_insertAfter == 0 ? Win.SWP_NOZORDER : 0);
        Win.SetWindowPos(Handle, _insertAfter, _targetPx.Left, _targetPx.Top,
            _targetPx.Right - _targetPx.Left, _targetPx.Bottom - _targetPx.Top, flags);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Handle = new WindowInteropHelper(this).Handle;
        Source = HwndSource.FromHwnd(Handle);
        WindowStyles.SetToolWindow(Handle, true);
        if (NoActivate) WindowStyles.SetNoActivate(Handle, true);
        Source?.AddHook(WndProc);
        ApplyPlacement();
    }

    protected virtual nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled) => 0;
}
