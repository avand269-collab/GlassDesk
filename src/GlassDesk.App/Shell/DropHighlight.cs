using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using GlassDesk.App.Finder;

namespace GlassDesk.App.Shell;

/// <summary>Hebt beim Ziehen den Ordner oder das Programm unter der Maus sanft an, damit klar ist, wohin die Datei geht.</summary>
public static class DropHighlight
{
    private static FrameworkElement? _current;
    private static Transform? _before;
    private static DateTime _seen;
    private static readonly DispatcherTimer Watch = new() { Interval = TimeSpan.FromMilliseconds(120) };

    // Beim Wechsel zwischen Unterelementen meldet WPF ständig „verlassen“. Verlässlich ist nur, dass DragOver ausbleibt.
    static DropHighlight() => Watch.Tick += (_, _) => { if (DateTime.UtcNow - _seen > TimeSpan.FromMilliseconds(250)) Set(null); };

    public static void Over(object source, FileItem? item) => Set(item is null ? null : Container(source as DependencyObject, item));

    public static void Clear() => Set(null);

    public static void Set(FrameworkElement? target)
    {
        _seen = DateTime.UtcNow;
        if (ReferenceEquals(target, _current)) return;
        if (_current is not null) { _current.RenderTransform = _before; _current = null; Watch.Stop(); }
        if (target is null) return;
        _current = target;
        _before = target.RenderTransform;
        double size = target.ActualWidth > 220 ? 1.015 : 1.1; // breite Zeilen nur ganz leicht
        var scale = new ScaleTransform(1, 1, target.ActualWidth / 2, target.ActualHeight / 2);
        target.RenderTransform = scale;
        var grow = new DoubleAnimation(size, TimeSpan.FromMilliseconds(App.Settings.Appearance.Animations ? 140 : 0)) { EasingFunction = new QuadraticEase() };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
        Watch.Start();
    }

    /// <summary>Das äußerste Element, das noch zu diesem Eintrag gehört.</summary>
    private static FrameworkElement? Container(DependencyObject? d, FileItem item)
    {
        FrameworkElement? outer = null;
        for (; d is not null; d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is FrameworkElement fe && ReferenceEquals(fe.DataContext, item)) outer = fe;
            else if (outer is not null) break;
        return outer;
    }
}
