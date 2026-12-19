using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using GlassDesk.App.Services;
using GlassDesk.App.Widgets;
using GlassDesk.Core;
using GlassDesk.Design.Controls;
using GlassDesk.Design.Theming;
using GlassDesk.Interop;

namespace GlassDesk.App.Shell;

public sealed record GlassNotification(string App, string Title, string Text, DateTime Time);

/// <summary>Mitteilungen, die GlassDesk selbst erzeugt (z. B. Hinweise und Fehler).</summary>
public static class NotificationStore
{
    private static readonly List<GlassNotification> Items = new();
    public static IReadOnlyList<GlassNotification> All => Items;
    public static event Action? Changed;

    public static void Add(string title, string text)
    {
        Items.Insert(0, new GlassNotification("GlassDesk", title, text, DateTime.Now));
        if (Items.Count > 20) Items.RemoveAt(Items.Count - 1);
        Changed?.Invoke();
    }

    public static void Clear() { Items.Clear(); Changed?.Invoke(); }
}

/// <summary>
/// Mitteilungszentrale (Klick auf die Uhr): Mitteilungen oben, Widgets darunter – rechts am Bildschirmrand.
/// Hinweis: Mitteilungen ANDERER Programme darf Windows nur Apps mit Paket-Identität zeigen;
/// die bleiben deshalb in Windows (Win+N) – das wird ehrlich angezeigt.
/// </summary>
public sealed class NotificationCenterWindow : Window
{
    private static NotificationCenterWindow? _open;
    private static DateTime _closedAt;

    private readonly StackPanel _root = new() { Margin = new Thickness(8) };
    private readonly DateTime _openedAt = DateTime.Now;
    private CompositionBackdrop? _backdrop;
    private bool _closing;
    private readonly DispatcherTimer _shapeTimer = new() { Interval = TimeSpan.FromMilliseconds(40) };
    private string _lastShapes = "";

    public static void Toggle(MonitorInfo monitor)
    {
        if (_open is not null) { _open.CloseAnimated(); return; }
        if ((DateTime.Now - _closedAt).TotalMilliseconds < 300) return;
        _open = new NotificationCenterWindow(monitor);
        _open.Show();
        _open.Activate();
    }

    private NotificationCenterWindow(MonitorInfo monitor)
    {
        Title = Loc.T("Mitteilungszentrale");
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        UseLayoutRounding = true;
        SetResourceReference(FontFamilyProperty, "SystemFont");
        SetResourceReference(ForegroundProperty, "LabelPrimaryBrush");
        FontSize = 13;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);

        double s = monitor.DpiScale;
        Width = 344 + 16;
        Left = monitor.Bounds.Right / s - Width - 4;
        Top = monitor.WorkArea.Top / s + 6;
        Height = (monitor.WorkArea.Bottom - monitor.WorkArea.Top) / s - 12;

        _root.Opacity = 0;
        Content = _root;
        Build();
        NotificationStore.Changed += Build;

        _shapeTimer.Tick += (_, _) => { _shapeTimer.Stop(); UpdateShapes(); };
        LayoutUpdated += (_, _) => { if (!_closing) { _shapeTimer.Stop(); _shapeTimer.Start(); } };
        Loaded += (_, _) =>
        {
            Win.SetForegroundWindow(new WindowInteropHelper(this).Handle);
            var d = Motion.Enabled ? TimeSpan.FromMilliseconds(220) : TimeSpan.Zero;
            _root.BeginAnimation(OpacityProperty, new DoubleAnimation(1, d) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        };
        Deactivated += (_, _) => { if ((DateTime.Now - _openedAt).TotalMilliseconds > 500) CloseAnimated(); };
        KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) CloseAnimated(); };
        Action<nint, bool> onFg = (h, _) => { if ((DateTime.Now - _openedAt).TotalMilliseconds > 500 && h != new WindowInteropHelper(this).Handle) Dispatcher.BeginInvoke(CloseAnimated); };
        if (ShellHost.Current is { } shellHost) shellHost.Tracker.ForegroundChanged += onFg;
        Closed += (_, _) =>
        {
            if (ShellHost.Current is { } host) host.Tracker.ForegroundChanged -= onFg;
            NotificationStore.Changed -= Build;
            _backdrop?.Dispose();
            _open = null;
            MemoryService.Schedule();
            _closedAt = DateTime.Now;
        };
    }

    private void Build()
    {
        _root.Children.Clear();
        var de = CultureInfo.GetCultureInfo("de-DE");

        // ---- Mitteilungen ----
        var header = new DockPanel { Margin = new Thickness(6, 0, 6, 6) };
        var clear = new Button { Content = "Alle löschen", FontSize = 11, MinWidth = 0, MinHeight = 22, Padding = new Thickness(10, 0, 10, 0), Visibility = NotificationStore.All.Count > 0 ? Visibility.Visible : Visibility.Collapsed };
        clear.Click += (_, _) => NotificationStore.Clear();
        DockPanel.SetDock(clear, Dock.Right);
        header.Children.Add(clear);
        header.Children.Add(new TextBlock { Text = DateTime.Now.ToString("dddd, d. MMMM", de), FontSize = 15, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center });
        _root.Children.Add(header);

        foreach (var n in NotificationStore.All.Take(3))
        {
            var card = Tile(new StackPanel
            {
                Children =
                {
                    new DockPanel { Children = { new TextBlock { Text = n.Time.ToString("HH:mm"), FontSize = 11, Opacity = 0.6, HorizontalAlignment = HorizontalAlignment.Right }, new TextBlock { Text = n.App, FontSize = 11, Opacity = 0.6 } } },
                    new TextBlock { Text = n.Title, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 2, 0, 0) },
                    new TextBlock { Text = n.Text, TextWrapping = TextWrapping.Wrap, Opacity = 0.85 },
                },
            }, 18);
            _root.Children.Add(card);
        }

        var winButton = new Button { Content = "Windows-Mitteilungen öffnen", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
        winButton.Click += (_, _) => { CloseAnimated(); Win.SendKeys(ShellActions.VK_LWIN, 0x4E); };
        _root.Children.Add(Tile(new StackPanel
        {
            Children =
            {
                new TextBlock { Text = NotificationStore.All.Count == 0 ? "Keine neuen GlassDesk-Mitteilungen" : "Mitteilungen anderer Programme", FontWeight = FontWeights.SemiBold },
                new TextBlock { Text = "Mitteilungen von Chrome, WhatsApp usw. zeigt Windows selbst an – Windows erlaubt GlassDesk nicht, sie mitzulesen.", TextWrapping = TextWrapping.Wrap, Opacity = 0.7, FontSize = 12, Margin = new Thickness(0, 4, 0, 0) },
                winButton,
            },
        }, 18));

        // ---- Widgets ----
        _root.Children.Add(new TextBlock { Text = "Widgets", Style = (Style)FindResource("SectionHeaderText"), Margin = new Thickness(6, 14, 0, 6) });
        _root.Children.Add(Spaced(new CalendarWidget { HorizontalAlignment = HorizontalAlignment.Left }));
        _root.Children.Add(Spaced(new WeatherWidget()));
        _root.Children.Add(Spaced(new WorldClockWidget()));
        if (App.Settings.Features.NowPlayingWidget) _root.Children.Add(Spaced(new NowPlayingWidget()));
        _root.Children.Add(Spaced(new SystemWidget()));
    }

    private static FrameworkElement Spaced(FrameworkElement e) { e.Margin = new Thickness(0, 0, 0, 10); return e; }

    private static Border Tile(UIElement content, double radius)
    {
        var b = new Border { CornerRadius = new CornerRadius(radius), Padding = new Thickness(14, 10, 14, 12), Margin = new Thickness(0, 0, 0, 10), BorderThickness = new Thickness(1), Tag = "tile", Child = content };
        b.SetResourceReference(Border.BackgroundProperty, "GlassTintBrush");
        b.SetResourceReference(Border.BorderBrushProperty, "GlassHighlightBrush");
        return b;
    }

    // ---------------- Glas hinter allen Kacheln ----------------

    private void UpdateShapes()
    {
        if (!IsLoaded || _closing) return;
        var dpi = VisualTreeHelper.GetDpi(this);
        var shapes = new List<(float, float, float, float, float)>();
        foreach (var (el, radius) in GlassShapes.Tiles(_root))
        {
            var p = el.TransformToAncestor(this).Transform(new Point(0, 0));
            if (p.Y + el.ActualHeight > ActualHeight) continue; // passt nicht mehr auf den Bildschirm
            shapes.Add(((float)(p.X * dpi.DpiScaleX), (float)(p.Y * dpi.DpiScaleY), (float)(el.ActualWidth * dpi.DpiScaleX), (float)(el.ActualHeight * dpi.DpiScaleY), (float)(radius * dpi.DpiScaleX)));
        }
        var key = string.Join(";", shapes.Select(s => $"{s.Item1:0},{s.Item2:0},{s.Item3:0},{s.Item4:0}"));
        if (key == _lastShapes) return;
        _lastShapes = key;
        try
        {
            if (_backdrop is null)
            {
                var tl = PointToScreen(new Point(0, 0));
                var br = PointToScreen(new Point(ActualWidth, ActualHeight));
                _backdrop = new CompositionBackdrop(new Native.RECT { Left = (int)tl.X, Top = (int)tl.Y, Right = (int)Math.Ceiling(br.X), Bottom = (int)Math.Ceiling(br.Y) });
                _backdrop.Show(new WindowInteropHelper(this).Handle);
            }
            _backdrop.SetShapes(shapes);
        }
        catch (Exception ex) { Log.Warn("Glas der Mitteilungszentrale nicht verfügbar", ex); }
    }

    public void CloseAnimated()
    {
        if (_closing) return;
        _closing = true;
        _backdrop?.Dispose();
        _backdrop = null;
        var fade = new DoubleAnimation(0, Motion.Enabled ? TimeSpan.FromMilliseconds(130) : TimeSpan.Zero);
        fade.Completed += (_, _) => Close();
        _root.BeginAnimation(OpacityProperty, fade);
    }
}

/// <summary>Findet alle Glaskacheln (Border oder GlassPanel mit Tag="tile") in einer Oberfläche.</summary>
public static class GlassShapes
{
    public static IEnumerable<(FrameworkElement element, double radius)> Tiles(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is Border { Tag: "tile" } b) { if (b.IsVisible && b.ActualWidth > 0) yield return (b, b.CornerRadius.TopLeft); continue; }
            if (child is GlassPanel { Tag: "tile" } g) { if (g.IsVisible && g.ActualWidth > 0) yield return (g, g.CornerRadius.TopLeft); continue; }
            foreach (var t in Tiles(child)) yield return t;
        }
    }
}
