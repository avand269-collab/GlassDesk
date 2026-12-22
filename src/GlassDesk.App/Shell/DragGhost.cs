using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using GlassDesk.Interop;

namespace GlassDesk.App.Shell;

/// <summary>
/// Beim Ziehen von Dateien geht ein halbdurchsichtiges Bild der Symbole mit der Maus mit – wie auf dem Mac.
/// Ein kleines eigenes Fenster, durch das alle Klicks hindurchgehen; es folgt dem Mauszeiger, bis das Ziehen endet.
/// </summary>
public sealed class DragGhost : Window
{
    private readonly DispatcherTimer _follow = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(12) };
    private nint _handle;

    private DragGhost(IReadOnlyList<ImageSource?> icons, string label, int count)
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        IsHitTestVisible = false;
        Opacity = 0.82;

        var stack = new Grid { Width = 64, Height = 64 };
        // Bis zu drei Symbole leicht versetzt übereinander, wie ein kleiner Stapel
        for (int i = Math.Min(icons.Count, 3) - 1; i >= 0; i--)
            stack.Children.Add(new Image
            {
                Source = icons[i], Width = 54, Height = 54,
                Margin = new Thickness(i * 5, i * 4, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            });
        if (count > 1)
            stack.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0xFF, 0x3B, 0x30)), CornerRadius = new CornerRadius(10),
                MinWidth = 20, Height = 20, Padding = new Thickness(6, 0, 6, 0),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                Child = new TextBlock { Text = count.ToString(), Foreground = Brushes.White, FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center },
            });
        var name = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xB0, 0x1C, 0x6D, 0xF2)), CornerRadius = new CornerRadius(4),
            Padding = new Thickness(5, 1, 5, 2), Margin = new Thickness(0, 2, 0, 0), HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 140,
            Child = new TextBlock { Text = label, Foreground = Brushes.White, FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis },
        };
        Content = new StackPanel { Children = { stack, name } };
        _follow.Tick += (_, _) => Place();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _handle = new WindowInteropHelper(this).Handle;
        WindowStyles.SetToolWindow(_handle, true);
        WindowStyles.SetNoActivate(_handle, true);
        WindowStyles.SetClickThrough(_handle);
    }

    private void Place()
    {
        if (_handle == 0 || !Win.GetCursorPos(out var p)) return;
        double s = VisualTreeHelper.GetDpi(this).DpiScaleX;
        int w = (int)(ActualWidth * s);
        Win.SetWindowPos(_handle, Win.HWND_TOPMOST, p.X - w / 2, p.Y + (int)(6 * s), 0, 0, Win.SWP_NOSIZE | Win.SWP_NOACTIVATE | Win.SWP_SHOWWINDOW);
    }

    /// <summary>
    /// Dateien so anbieten wie der Windows Explorer: das echte Shell-Datenobjekt enthält alle Formate, die
    /// andere Programme erwarten. Nur wenn Windows keins liefert, bleibt die einfache Dateiliste.
    /// </summary>
    public static DataObject FileData(IReadOnlyList<string> paths)
    {
        try { if (ShellNative.CreateDataObject(paths) is { } shell) return new DataObject(shell); }
        catch (Exception ex) { Core.Log.Warn("Shell-Datenobjekt nicht verfügbar", ex); }
        return new DataObject(DataFormats.FileDrop, paths.ToArray());
    }

    /// <summary>Startet das Ziehen mit mitlaufendem Bild. Kehrt zurück, wenn losgelassen wurde.</summary>
    public static DragDropEffects Run(DependencyObject source, DataObject data, DragDropEffects allowed, IReadOnlyList<ImageSource?> icons, string label, int count)
    {
        DragGhost? ghost = null;
        try
        {
            ghost = new DragGhost(icons, label, count) { Left = -32000, Top = -32000 };
            ghost.Show();
            ghost.Place();
            ghost._follow.Start();
        }
        catch (Exception) { ghost = null; }
        try { return DragDrop.DoDragDrop(source, data, allowed); }
        finally
        {
            if (ghost is not null) { ghost._follow.Stop(); ghost.Close(); }
        }
    }
}
