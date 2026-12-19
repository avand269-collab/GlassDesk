using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using GlassDesk.Core;
using GlassDesk.Design.Theming;
using GlassDesk.Interop;

namespace GlassDesk.Design.Controls;

/// <summary>
/// Basisfenster für alle GlassDesk-Fenster: rahmenlos, große macOS-Ecken,
/// echte Unschärfe hinter dem Fenster (DWM) und Ampel-Knöpfe über SystemCommands.
/// </summary>
public class GlassWindow : Window
{
    static GlassWindow()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(GlassWindow), new FrameworkPropertyMetadata(typeof(GlassWindow)));
    }

    public static readonly DependencyProperty WindowCornerRadiusProperty = DependencyProperty.Register(
        nameof(WindowCornerRadius), typeof(CornerRadius), typeof(GlassWindow),
        new PropertyMetadata(new CornerRadius(26), (d, _) => ((GlassWindow)d).UpdateRegion()));

    public static readonly DependencyProperty MaterialProperty = DependencyProperty.Register(
        nameof(Material), typeof(GlassMaterial?), typeof(GlassWindow),
        new PropertyMetadata(null, (d, _) => ((GlassWindow)d).ApplyMaterial()));

    public static readonly DependencyProperty TintProperty = DependencyProperty.Register(
        nameof(Tint), typeof(Brush), typeof(GlassWindow), new PropertyMetadata(null));

    public static readonly DependencyProperty TitleBarHeightProperty = DependencyProperty.Register(
        nameof(TitleBarHeight), typeof(double), typeof(GlassWindow),
        new PropertyMetadata(0.0, (d, e) => ((GlassWindow)d)._chrome.CaptionHeight = (double)e.NewValue));

    public static readonly DependencyProperty ShowInSwitcherProperty = DependencyProperty.Register(
        nameof(ShowInSwitcher), typeof(bool), typeof(GlassWindow), new PropertyMetadata(true));

    private static readonly DependencyPropertyKey IsSolidMaterialKey = DependencyProperty.RegisterReadOnly(
        nameof(IsSolidMaterial), typeof(bool), typeof(GlassWindow), new PropertyMetadata(false));
    public static readonly DependencyProperty IsSolidMaterialProperty = IsSolidMaterialKey.DependencyProperty;

    public CornerRadius WindowCornerRadius { get => (CornerRadius)GetValue(WindowCornerRadiusProperty); set => SetValue(WindowCornerRadiusProperty, value); }
    /// <summary>null = Material aus den Einstellungen.</summary>
    public GlassMaterial? Material { get => (GlassMaterial?)GetValue(MaterialProperty); set => SetValue(MaterialProperty, value); }
    public Brush? Tint { get => (Brush?)GetValue(TintProperty); set => SetValue(TintProperty, value); }
    public double TitleBarHeight { get => (double)GetValue(TitleBarHeightProperty); set => SetValue(TitleBarHeightProperty, value); }
    public bool ShowInSwitcher { get => (bool)GetValue(ShowInSwitcherProperty); set => SetValue(ShowInSwitcherProperty, value); }
    public bool IsSolidMaterial => (bool)GetValue(IsSolidMaterialProperty);

    public GlassMaterial EffectiveMaterial => Material ?? ThemeManager.Material;
    public nint Handle => _hwnd;

    private readonly WindowChrome _chrome;
    private nint _hwnd;

    public GlassWindow()
    {
        // Bewusst MIT Rahmen-Stil: DWM zeichnet Unschärfe/Acryl nur für Fenster mit Rahmen.
        // Die WindowChrome blendet Titelleiste und Rahmen trotzdem komplett aus.
        WindowStyle = WindowStyle.SingleBorderWindow;
        Background = Brushes.Transparent;
        _chrome = new WindowChrome
        {
            CaptionHeight = 0,
            GlassFrameThickness = new Thickness(-1),
            ResizeBorderThickness = new Thickness(6),
            CornerRadius = new CornerRadius(0),
            UseAeroCaptionButtons = false,
        };
        WindowChrome.SetWindowChrome(this, _chrome);

        CommandBindings.Add(new CommandBinding(SystemCommands.CloseWindowCommand, (_, _) => SystemCommands.CloseWindow(this)));
        CommandBindings.Add(new CommandBinding(SystemCommands.MinimizeWindowCommand, (_, _) => SystemCommands.MinimizeWindow(this)));
        CommandBindings.Add(new CommandBinding(SystemCommands.MaximizeWindowCommand, (_, _) =>
        {
            if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
            else SystemCommands.MaximizeWindow(this);
        }));

        SizeChanged += (_, _) => UpdateRegion();
        StateChanged += (_, _) => UpdateRegion();
        DpiChanged += (_, _) => UpdateRegion();
        Loaded += (_, _) => { ApplyMaterial(); UpdateRegion(); };
        ContentRendered += (_, _) => UpdateRegion();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        // Zuerst merken: Die Fensterrahmen-Logik kann "Loaded" schon während base.OnSourceInitialized auslösen.
        _hwnd = new WindowInteropHelper(this).Handle;
        base.OnSourceInitialized(e);
        if (HwndSource.FromHwnd(_hwnd)?.CompositionTarget is { } target)
            target.BackgroundColor = Colors.Transparent;
        if (!ShowInSwitcher)
        {
            ShowInTaskbar = false;
            WindowStyles.SetToolWindow(_hwnd, true);
        }
        ThemeManager.Changed += OnThemeChanged;
        HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);
        ApplyMaterial();
        UpdateRegion();
    }

    /// <summary>"Zoomen" (maximieren) füllt genau den freien Bereich zwischen Menüleiste und Dock.</summary>
    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        const int WM_NCHITTEST = 0x0084;
        // Die runden Ecken schneiden den Bereich ab, in dem Windows "Ecke ziehen" erkennt.
        // Deshalb erkennen wir die Ecken selbst – großzügig, wie auf dem Mac.
        if (msg == WM_NCHITTEST && WindowState == WindowState.Normal
            && ResizeMode is ResizeMode.CanResize or ResizeMode.CanResizeWithGrip
            && Win.GetWindowRect(hwnd, out var wr))
        {
            int x = unchecked((short)(long)lParam), y = unchecked((short)((long)lParam >> 16));
            double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            int grab = (int)(Math.Max(16, WindowCornerRadius.BottomRight * 0.75) * scale);
            bool left = x < wr.Left + grab, right = x >= wr.Right - grab, top = y < wr.Top + grab, bottom = y >= wr.Bottom - grab;
            int hit = (bottom, right, left, top) switch
            {
                (true, true, _, _) => 17,  // HTBOTTOMRIGHT
                (true, _, true, _) => 16,  // HTBOTTOMLEFT
                (_, true, _, true) => 14,  // HTTOPRIGHT
                (_, _, true, true) => 13,  // HTTOPLEFT
                _ => 0,
            };
            if (hit != 0 && x >= wr.Left && x < wr.Right && y >= wr.Top && y < wr.Bottom) { handled = true; return hit; }
        }
        const int WM_GETMINMAXINFO = 0x0024;
        if (msg == WM_GETMINMAXINFO && Monitors.AreasFor(hwnd) is { } a)
        {
            var mmi = System.Runtime.InteropServices.Marshal.PtrToStructure<MINMAXINFO>(lParam);
            mmi.ptMaxPosition.X = a.work.Left - a.monitor.Left;
            mmi.ptMaxPosition.Y = a.work.Top - a.monitor.Top;
            mmi.ptMaxSize.X = a.work.Right - a.work.Left;
            mmi.ptMaxSize.Y = a.work.Bottom - a.work.Top;
            System.Runtime.InteropServices.Marshal.StructureToPtr(mmi, lParam, false);
        }
        return 0;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct MINMAXINFO { public POINT ptReserved, ptMaxSize, ptMaxPosition, ptMinTrackSize, ptMaxTrackSize; }

    protected override void OnClosed(EventArgs e)
    {
        ThemeManager.Changed -= OnThemeChanged;
        base.OnClosed(e);
    }

    private void OnThemeChanged(object? sender, EventArgs e) => ApplyMaterial();

    /// <summary>Setzt Unschärfe/Material neu – z. B. nach einem Wechsel in den Einstellungen.</summary>
    public void ApplyMaterial()
    {
        if (_hwnd == 0) return;
        var m = EffectiveMaterial;
        SetValue(IsSolidMaterialKey, m == GlassMaterial.Solid);

        Dwm.SetDarkMode(_hwnd, ThemeManager.IsDark);
        Dwm.SetCornerPreference(_hwnd, DwmCorner.DoNotRound);
        Dwm.SetBorderColorNone(_hwnd);
        Dwm.ExtendFrameIntoClientArea(_hwnd);

        switch (m)
        {
            case GlassMaterial.Solid:
                Dwm.SetAccent(_hwnd, AccentState.Disabled);
                Dwm.SetBackdrop(_hwnd, DwmBackdrop.None);
                break;
            case GlassMaterial.Blur:
                Dwm.SetBackdrop(_hwnd, DwmBackdrop.None);
                Dwm.SetAccent(_hwnd, AccentState.BlurBehind);
                break;
            // Hinweis: Der Windows-eigene Acryl-Hintergrund (DWMSBT) bleibt bei Fenstern mit
            // abgerundeter Region schwarz (getestet auf Build 26300) – daher wie Acryl behandeln.
            case GlassMaterial.Acrylic:
            case GlassMaterial.SystemAcrylic:
                Dwm.SetBackdrop(_hwnd, DwmBackdrop.None);
                Dwm.SetAccent(_hwnd, AccentState.AcrylicBlurBehind, ThemeManager.IsDark ? 0x40201010u : 0x40F8F6F5u);
                break;
        }
    }

    /// <summary>Optional: Fenster besteht nur aus diesen abgerundeten Flächen (Position in DIP relativ zum Fenster).
    /// So bekommt jede Kachel echte Unschärfe und die Lücken dazwischen bleiben durchsichtig.</summary>
    public Func<IEnumerable<(Rect rect, double radius)>>? RegionProvider { get; set; }

    public void UpdateRegion()
    {
        if (_hwnd == 0 || ActualWidth <= 0) return;
        if (Environment.GetEnvironmentVariable("GLASSDESK_NOREGION") == "1") return; // nur zum Testen
        var dpi = VisualTreeHelper.GetDpi(this);
        if (RegionProvider is not null)
        {
            double sx = dpi.DpiScaleX, sy = dpi.DpiScaleY;
            var parts = RegionProvider().ToList();
            if (parts.Count == 0) return; // Layout noch nicht fertig – später erneut
            Regions.SetRoundRects(_hwnd, parts.Select(p => (
                (int)Math.Round(p.rect.X * sx), (int)Math.Round(p.rect.Y * sy),
                (int)Math.Round(p.rect.Width * sx), (int)Math.Round(p.rect.Height * sy),
                (int)Math.Round(p.radius * sx))).ToList());
            return;
        }
        double r = WindowState == WindowState.Maximized ? 0 : WindowCornerRadius.TopLeft;
        Dwm.SetRoundedRegion(_hwnd,
            (int)Math.Ceiling(ActualWidth * dpi.DpiScaleX),
            (int)Math.Ceiling(ActualHeight * dpi.DpiScaleY),
            (int)Math.Round(r * dpi.DpiScaleX));
    }
}
