using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using GlassDesk.Core;
using GlassDesk.Design.Theming;
using GlassDesk.Interop;

namespace GlassDesk.App.Shell;

/// <summary>
/// Eine einzelne abgerundete Fläche mit echter Unschärfe hinter einer Kachel.
/// Windows begrenzt die Unschärfe nur bei einer einfachen runden Form sauber –
/// deshalb bekommt jede Kachel ihre eigene Fläche. Mausklicks gehen hindurch.
/// </summary>
public sealed class BlurPane : Window
{
    private readonly Native.RECT _px;
    private readonly int _radiusPx;

    public BlurPane(Native.RECT px, int radiusPx)
    {
        _px = px;
        _radiusPx = radiusPx;
        WindowStyle = WindowStyle.SingleBorderWindow; // DWM braucht den Rahmen-Stil, die Chrome blendet ihn aus
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Background = Brushes.Transparent;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = -32000; Top = -32000; Width = 10; Height = 10;
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 0, GlassFrameThickness = new Thickness(-1), ResizeBorderThickness = new Thickness(0), UseAeroCaptionButtons = false });
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var h = new WindowInteropHelper(this).Handle;
        if (HwndSource.FromHwnd(h)?.CompositionTarget is { } t) t.BackgroundColor = Colors.Transparent;
        WindowStyles.SetToolWindow(h, true);
        WindowStyles.SetNoActivate(h, true);
        // WS_EX_TRANSPARENT: Klicks gehen an das Fenster darüber
        long ex = Native.GetWindowLongPtr(h, -20);
        Native.SetWindowLongPtr(h, -20, (nint)(ex | 0x20));
        Dwm.SetDarkMode(h, ThemeManager.IsDark);
        Dwm.SetCornerPreference(h, DwmCorner.DoNotRound);
        Dwm.SetBorderColorNone(h);
        Dwm.ExtendFrameIntoClientArea(h);
        if (ThemeManager.Material != GlassMaterial.Solid) Dwm.SetAccent(h, ThemeManager.Material == GlassMaterial.Acrylic ? AccentState.AcrylicBlurBehind : AccentState.BlurBehind,
            ThemeManager.IsDark ? 0x40201010u : 0x40F8F6F5u);
        int w = _px.Right - _px.Left, hgt = _px.Bottom - _px.Top;
        Win.SetWindowPos(h, Win.HWND_TOPMOST, _px.Left, _px.Top, w, hgt, Win.SWP_NOACTIVATE);
        Dwm.SetRoundedRegion(h, w, hgt, _radiusPx);
    }
}
