using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using GlassDesk.Core;
using GlassDesk.Design.Theming;
using GlassDesk.Interop;

namespace GlassDesk.Design.Controls;

/// <summary>Die drei Fensterknöpfe (Schließen, Minimieren, Zoomen).</summary>
public class TrafficLights : Control
{
    static TrafficLights()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(TrafficLights), new FrameworkPropertyMetadata(typeof(TrafficLights)));
    }
}

/// <summary>Eigenes Standard-Hintergrundbild (blaue Wellen), solange kein eigenes Bild gewählt ist.</summary>
public class DefaultWallpaper : Control
{
    static DefaultWallpaper()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(DefaultWallpaper), new FrameworkPropertyMetadata(typeof(DefaultWallpaper)));
    }
}

/// <summary>
/// Angehängte Eigenschaft für Menüs, Tooltips und Popups: gibt deren Fenster echte
/// Unschärfe und abgerundete Ecken.
/// </summary>
public static class GlassPopup
{
    private static readonly List<DependencyObject> ActiveOwners = new();

    private static void DisposeBackdrop(DependencyObject o)
    {
        (o.GetValue(BackdropProperty) as IDisposable)?.Dispose();
        o.ClearValue(BackdropProperty);
        ActiveOwners.Remove(o);
    }

    private static bool IsOpen(DependencyObject o) => o switch
    {
        ContextMenu c => c.IsOpen,
        ToolTip t => t.IsOpen,
        Popup p => p.IsOpen,
        _ => false,
    };

    /// <summary>Entfernt alle Glasflächen, deren Menü nicht mehr offen ist (oder alle).</summary>
    public static void DisposeStale(bool all = false)
    {
        foreach (var o in ActiveOwners.ToList())
            if (all || !IsOpen(o)) DisposeBackdrop(o);
    }

    private static void OnRootUnloaded(object sender, RoutedEventArgs e) => DisposeStale();

    private static void OnClosedCm(object sender, RoutedEventArgs e) => DisposeBackdrop((DependencyObject)sender);
    private static void OnClosedTt(object sender, RoutedEventArgs e) => DisposeBackdrop((DependencyObject)sender);
    private static void OnClosedPopup(object? sender, EventArgs e) { if (sender is DependencyObject d) DisposeBackdrop(d); }

    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(GlassPopup), new PropertyMetadata(false, OnIsEnabledChanged));

    public static readonly DependencyProperty CornerRadiusProperty = DependencyProperty.RegisterAttached(
        "CornerRadius", typeof(double), typeof(GlassPopup), new PropertyMetadata(12.0));

    private static readonly DependencyProperty HookedProperty = DependencyProperty.RegisterAttached(
        "Hooked", typeof(bool), typeof(GlassPopup), new PropertyMetadata(false));

    public static bool GetIsEnabled(DependencyObject o) => (bool)o.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(DependencyObject o, bool v) => o.SetValue(IsEnabledProperty, v);
    public static double GetCornerRadius(DependencyObject o) => (double)o.GetValue(CornerRadiusProperty);
    public static void SetCornerRadius(DependencyObject o, double v) => o.SetValue(CornerRadiusProperty, v);

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is not true) return;
        switch (d)
        {
            case ContextMenu cm:
                cm.Opened += (_, _) => Apply(cm, cm);
                break;
            case ToolTip tt:
                tt.Opened += (_, _) => Apply(tt, tt);
                break;
            case Popup p:
                p.Opened += (_, _) => { if (p.Child is FrameworkElement c) Apply(c, p); };
                break;
        }
    }

    /// <summary>
    /// Von der App gesetzt: erzeugt eine weich gerundete Glasfläche (Bildschirm-Pixel, Radius in Pixeln)
    /// hinter dem Menü. Ohne Fabrik wird die einfache DWM-Unschärfe verwendet.
    /// </summary>
    public static Func<int, int, int, int, int, nint, IDisposable?>? BackdropFactory { get; set; }

    private static readonly DependencyProperty BackdropProperty = DependencyProperty.RegisterAttached(
        "Backdrop", typeof(IDisposable), typeof(GlassPopup), new PropertyMetadata(null));

    private static void Apply(FrameworkElement root, DependencyObject owner)
    {
        if (PresentationSource.FromVisual(root) is not HwndSource src) return;
        nint hwnd = src.Handle;
        double radius = GetCornerRadius(owner);

        DisposeBackdrop(owner);
        DisposeStale();
        if (ThemeManager.Material != GlassMaterial.Solid)
        {
            IDisposable? backdrop = null;
            if (BackdropFactory is not null && root.ActualWidth > 0)
            {
                var dpi0 = System.Windows.Media.VisualTreeHelper.GetDpi(root);
                var tl = root.PointToScreen(new Point(0, 0));
                try
                {
                    backdrop = BackdropFactory((int)tl.X, (int)tl.Y,
                        (int)Math.Ceiling(root.ActualWidth * dpi0.DpiScaleX), (int)Math.Ceiling(root.ActualHeight * dpi0.DpiScaleY),
                        (int)Math.Round(radius * dpi0.DpiScaleX), hwnd);
                }
                catch (Exception) { backdrop = null; }
            }
            if (backdrop is not null)
            {
                (owner.GetValue(BackdropProperty) as IDisposable)?.Dispose();
                owner.SetValue(BackdropProperty, backdrop);
                ActiveOwners.Add(owner);
                root.Unloaded -= OnRootUnloaded;
                root.Unloaded += OnRootUnloaded;
                switch (owner)
                {
                    case ContextMenu cm: cm.Closed -= OnClosedCm; cm.Closed += OnClosedCm; break;
                    case ToolTip tt: tt.Closed -= OnClosedTt; tt.Closed += OnClosedTt; break;
                    case Popup p: p.Closed -= OnClosedPopup; p.Closed += OnClosedPopup; break;
                }
            }
            else Dwm.SetAccent(hwnd, AccentState.BlurBehind);
        }

        void UpdateRegion()
        {
            if (root.ActualWidth <= 0) return;
            var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(root);
            Dwm.SetRoundedRegion(hwnd,
                (int)Math.Ceiling(root.ActualWidth * dpi.DpiScaleX),
                (int)Math.Ceiling(root.ActualHeight * dpi.DpiScaleY),
                (int)Math.Round(radius * dpi.DpiScaleX));
        }

        UpdateRegion();
        if (!(bool)root.GetValue(HookedProperty))
        {
            root.SetValue(HookedProperty, true);
            root.SizeChanged += (_, _) => UpdateRegion();
        }
    }
}
