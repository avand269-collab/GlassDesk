using GlassDesk.App.Services;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using GlassDesk.Core;
using GlassDesk.Design.Controls;
using GlassDesk.Interop;

namespace GlassDesk.App.Shell;

public sealed record PreviewTarget(nint Hwnd, string Title);

/// <summary>Live-Vorschau aller Fenster einer App beim Überfahren des Dock-Symbols (wie die Windows-Taskleiste).</summary>
public sealed class WindowPreview : GlassWindow
{
    private const double CardWidth = 224, ThumbHeight = 126;
    private readonly List<(nint thumb, Border slot)> _thumbs = new();
    private readonly IReadOnlyList<PreviewTarget> _targets;
    private readonly double _centerX, _bottom;
    private readonly MonitorInfo _monitor;

    public WindowPreview(IReadOnlyList<PreviewTarget> targets, double centerX, double bottom, MonitorInfo monitor)
    {
        _targets = targets.Take(Math.Max(1, (int)(monitor.Width / monitor.DpiScale / (CardWidth + 12)) - 1)).ToList();
        _centerX = centerX; _bottom = bottom; _monitor = monitor;
        Title = Loc.T("Fenster-Vorschau");
        Material = GlassMaterial.Solid;
        WindowCornerRadius = new CornerRadius(16);
        ShowInSwitcher = false;
        ShowActivated = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = -32000;

        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6) };
        foreach (var t in _targets) row.Children.Add(Card(t));
        Content = row;

        Loaded += (_, _) => Dispatcher.BeginInvoke(PlaceAndRegister, System.Windows.Threading.DispatcherPriority.Loaded);
        Closed += (_, _) => { foreach (var (thumb, _) in _thumbs) ShellNative.UnregisterThumbnail(thumb); _thumbs.Clear(); };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        WindowStyles.SetNoActivate(new WindowInteropHelper(this).Handle, true);
    }

    private FrameworkElement Card(PreviewTarget target)
    {
        var slot = new Border { Height = ThumbHeight, CornerRadius = new CornerRadius(8), Tag = target };
        slot.SetResourceReference(BackgroundProperty, "HoverFillBrush");

        var close = new Button { Content = "", Style = (Style)FindResource("ToolbarButton"), MinWidth = 24, Height = 22, Padding = new Thickness(0), FontSize = 10, ToolTip = "Schließen" };
        close.Click += (_, _) => { Win.RequestClose(target.Hwnd); Close(); };
        DockPanel.SetDock(close, Dock.Right);
        var head = new DockPanel { Margin = new Thickness(4, 0, 0, 5) };
        head.Children.Add(close);
        head.Children.Add(new TextBlock { Text = target.Title, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });

        var card = new Border { Width = CardWidth, Padding = new Thickness(6), Margin = new Thickness(0), CornerRadius = new CornerRadius(11), Background = Brushes.Transparent, Child = new StackPanel { Children = { head, slot } } };
        card.MouseEnter += (_, _) => card.SetResourceReference(BackgroundProperty, "HoverFillBrush");
        card.MouseLeave += (_, _) => card.Background = Brushes.Transparent;
        card.MouseLeftButtonUp += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject d && IsInside(d, close)) return;
            Win.Activate(target.Hwnd);
            Close();
        };
        return card;
    }

    private static bool IsInside(DependencyObject d, DependencyObject parent)
    {
        for (var c = d; c is not null; c = c is Visual ? VisualTreeHelper.GetParent(c) : LogicalTreeHelper.GetParent(c))
            if (ReferenceEquals(c, parent)) return true;
        return false;
    }

    private void PlaceAndRegister()
    {
        double s = _monitor.DpiScale, minX = _monitor.Bounds.Left / s + 6, maxX = _monitor.Bounds.Right / s - ActualWidth - 6;
        Left = Math.Clamp(_centerX - ActualWidth / 2, minX, Math.Max(minX, maxX));
        Top = _bottom - ActualHeight;
        var hwnd = new WindowInteropHelper(this).Handle;
        var dpi = VisualTreeHelper.GetDpi(this);
        foreach (var slot in Slots(this))
        {
            var target = (PreviewTarget)slot.Tag;
            nint thumb = ShellNative.RegisterThumbnail(hwnd, target.Hwnd);
            if (thumb == 0) continue;
            _thumbs.Add((thumb, slot));
            var (w, h) = ShellNative.ThumbnailSize(thumb);
            var p = slot.TransformToAncestor(this).Transform(new Point(0, 0));
            double sw = slot.ActualWidth * dpi.DpiScaleX, sh = slot.ActualHeight * dpi.DpiScaleY;
            double scale = w > 0 && h > 0 ? Math.Min(sw / w, sh / h) : 1;
            double dw = w > 0 ? w * scale : sw, dh = h > 0 ? h * scale : sh;
            int x = (int)(p.X * dpi.DpiScaleX + (sw - dw) / 2), y = (int)(p.Y * dpi.DpiScaleY + (sh - dh) / 2);
            ShellNative.PlaceThumbnail(thumb, new Native.RECT { Left = x, Top = y, Right = x + (int)dw, Bottom = y + (int)dh });
        }
    }

    private static IEnumerable<Border> Slots(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var c = VisualTreeHelper.GetChild(parent, i);
            if (c is Border { Tag: PreviewTarget } b) yield return b;
            foreach (var s in Slots(c)) yield return s;
        }
    }
}
