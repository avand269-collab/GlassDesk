using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using GlassDesk.Interop;

namespace GlassDesk.App.Shell;

/// <summary>
/// Die roten, gelben und grünen Mac-Knöpfe oben links am gerade aktiven Programm. Ein kleines eigenes
/// Fenster liegt nur darüber – im Programm selbst wird nichts verändert oder geladen. Der Streifen
/// dahinter bekommt die Farbe der Titelleiste, der Titel steht neben den Knöpfen.
/// Programme mit selbstgezeichneter Titelleiste (Chrome, Office, VS Code …) bleiben ausgenommen.
/// </summary>
public sealed class ForeignWindowButtons : Window
{
    private static readonly string[] Excluded = ["Chrome_WidgetWin_1", "ApplicationFrameWindow", "CabinetWClass", "Windows.UI.Core.CoreWindow", "MozillaWindowClass", "OpusApp", "XLMAIN", "PPTFrameClass", "rctrl_renwnd32"];
    private const double ButtonsW = 58, TextGap = 8;
    private nint _target;
    private ProcessWinEvents? _moves;
    private nint _handle;
    private readonly List<Path> _glyphs = new();
    private readonly Border _plate = new();
    private readonly TextBlock _title = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(10 + ButtonsW + TextGap - 7, 0, 6, 0) };
    private DateTime _sampled;

    public ForeignWindowButtons()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Width = 120; Height = 30;
        Title = "GlassDesk Fensterknöpfe";
        _title.FontFamily = SystemFonts.CaptionFontFamily;
        _title.FontSize = SystemFonts.CaptionFontSize;
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(10, 0, 0, 0), Background = Brushes.Transparent };
        row.Children.Add(Light("#FFFF5F57", "#B34D0000", Geometry.Parse("M0,0 L5,5 M5,0 L0,5"), false, () => Win.RequestClose(_target), "Schließen"));
        row.Children.Add(Light("#FFFEBC2E", "#CC995700", Geometry.Parse("M0,0 L6,0"), false, () => Win.Minimize(_target), "Minimieren"));
        row.Children.Add(Light("#FF28C840", "#CC006500", Geometry.Parse("M0,0 L4.4,0 L0,4.4 Z M6,6 L1.6,6 L6,1.6 Z"), true, () => Win.ToggleMaximize(_target), "Zoomen"));
        row.MouseEnter += (_, _) => SetGlyphs(true);
        row.MouseLeave += (_, _) => SetGlyphs(false);
        var grid = new Grid();
        grid.Children.Add(_title);
        grid.Children.Add(row);
        _plate.Child = grid;
        // Klicks auf den Titel-Streifen holen das Programm nach vorne, Ziehen verschiebt es, Doppelklick zoomt
        _plate.MouseLeftButtonDown += (_, e) =>
        {
            if (_target == 0 || e.Handled) return;
            if (e.ClickCount == 2) { Win.ToggleMaximize(_target); return; }
            Win.Activate(_target);
            ReleaseCapture();
            SendMessage(_target, 0xA1 /* WM_NCLBUTTONDOWN */, 2 /* HTCAPTION */, 0);
        };
        Content = _plate;
    }

    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern nint SendMessage(nint hwnd, int msg, nint w, nint l);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);

    private Grid Light(string fill, string ink, Geometry glyph, bool filled, Action click, string tip)
    {
        var path = new Path { Data = glyph, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Hidden };
        var brush = (Brush)new BrushConverter().ConvertFromString(ink)!;
        if (filled) path.Fill = brush; else { path.Stroke = brush; path.StrokeThickness = 1.15; path.StrokeStartLineCap = path.StrokeEndLineCap = PenLineCap.Round; }
        _glyphs.Add(path);
        var g = new Grid { Width = 13, Height = 13, Margin = new Thickness(0, 0, 7, 0), Cursor = Cursors.Hand, ToolTip = tip, Background = Brushes.Transparent };
        g.Children.Add(new Ellipse { Fill = (Brush)new BrushConverter().ConvertFromString(fill)!, Stroke = new SolidColorBrush(Color.FromArgb(0x1F, 0, 0, 0)), StrokeThickness = 0.5 });
        g.Children.Add(path);
        g.MouseLeftButtonDown += (_, e) => e.Handled = true;
        g.MouseLeftButtonUp += (_, e) => { e.Handled = true; if (_target != 0 && Win.IsWindow(_target)) click(); };
        return g;
    }

    private void SetGlyphs(bool visible)
    {
        foreach (var p in _glyphs) p.Visibility = visible ? Visibility.Visible : Visibility.Hidden;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _handle = new WindowInteropHelper(this).Handle;
        WindowStyles.SetToolWindow(_handle, true);
        WindowStyles.SetNoActivate(_handle, true);
    }

    /// <summary>
    /// Passt das Fenster zu den Mac-Knöpfen? Nur Programmfenster, deren Titelleiste Windows selbst zeichnet.
    /// Zeichnet ein Programm seine Titelleiste selbst, reicht sein Inhalt bis ganz nach oben – dann bleibt es unberührt.
    /// </summary>
    public static bool Eligible(nint hwnd)
    {
        if (hwnd == 0 || !Win.IsWindow(hwnd) || !IsWindowVisible(hwnd) || Win.IsIconic(hwnd)) return false;
        if (Win.GetProcessId(hwnd) == (uint)Environment.ProcessId) return false;
        int style = ForeignWindow.Style(hwnd);
        if ((style & 0x40000000) != 0) return false; // WS_CHILD
        if ((style & ForeignWindow.WS_CAPTION) != ForeignWindow.WS_CAPTION || (style & ForeignWindow.WS_SYSMENU) == 0) return false;
        var cls = Native.GetClassName(hwnd) ?? "";
        if (Excluded.Any(x => cls.StartsWith(x, StringComparison.Ordinal))) return false;
        if (Win.IsCloaked(hwnd)) return false;
        if (ForeignWindow.CaptionButtons(hwnd) is not { } caption || !Win.GetWindowRect(hwnd, out var r)) return false;
        return ForeignWindow.ClientTop(hwnd) is { } clientTop && clientTop >= r.Top + caption.Bottom - 2;
    }

    public void Follow(nint hwnd)
    {
        if (hwnd == _target && IsVisible) { Place(); return; }
        Detach();
        if (!App.Settings.Features.MacButtonsOnApps || !Eligible(hwnd)) { Hide(); return; }
        _target = hwnd;
        _sampled = default;
        _moves = new ProcessWinEvents(Win.GetProcessId(hwnd), moved => { if (moved == _target) Dispatcher.BeginInvoke(Place); });
        Place();
    }

    /// <summary>Regelmäßig prüfen: Programm gewechselt, geschlossen oder minimiert → Knöpfe anpassen.</summary>
    public void Check(nint foreground)
    {
        if (!IsVisible) { if (foreground != 0 && Eligible(foreground)) Follow(foreground); return; }
        if (foreground != 0 && foreground != _target && Eligible(foreground)) { Follow(foreground); return; }
        if (_target == 0 || !Win.IsWindow(_target) || Win.IsIconic(_target) || !IsWindowVisible(_target)) { Detach(); return; }
        Place();
    }

    public void Detach()
    {
        _moves?.Dispose();
        _moves = null;
        _target = 0;
        SetGlyphs(false);
        if (IsVisible) Hide();
    }

    private void Place()
    {
        if (_target == 0) return;
        if (!Win.IsWindow(_target) || Win.IsIconic(_target) || ForeignWindow.CaptionButtons(_target) is not { } caption || !Win.GetWindowRect(_target, out var r)) { Hide(); return; }
        var monitor = Monitors.All().FirstOrDefault(m => m.Handle == Monitors.FromWindow(_target));
        if (monitor is not null && Win.IsFullscreenOn(_target, monitor.Bounds)) { Hide(); return; }
        double s = ForeignWindow.Scale(_target);
        var frame = ForeignWindow.VisibleBounds(_target) ?? r;
        int left = frame.Left + 1, top = Math.Max(r.Top + caption.Top, frame.Top + 1), height = r.Top + caption.Bottom - top;
        int maxWidth = r.Left + caption.Left - left - (int)(8 * s);
        if (height < 12 || maxWidth < (int)(ButtonsW * s) + 10) { Hide(); return; }

        // Titel neben die Knöpfe, Streifen in Titelleistenfarbe überdeckt Symbol und alten Titel
        string text = Win.GetTitle(_target);
        if (_title.Text != text) _title.Text = text;
        if (DateTime.Now - _sampled > TimeSpan.FromSeconds(1)) Sample(r.Left + caption.Left - (int)(4 * s), top + height / 2);
        double textW = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(_title.FontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), _title.FontSize, Brushes.Black, 1).WidthIncludingTrailingWhitespace;
        int width = Math.Min(maxWidth, (int)Math.Ceiling((10 + ButtonsW + TextGap + textW + 14) * s));

        if (!IsVisible) Show();
        if (_handle == 0) return;
        Win.SetWindowPos(_handle, Win.HWND_TOPMOST, left, top, width, height, Win.SWP_NOACTIVATE | Win.SWP_SHOWWINDOW);
    }

    /// <summary>Farbe der Titelleiste an einer leeren Stelle lesen (links neben den Windows-Knöpfen).</summary>
    private void Sample(int x, int y)
    {
        _sampled = DateTime.Now;
        var dc = GetDC(0);
        if (dc == 0) return;
        uint px = GetPixel(dc, x, y);
        ReleaseDC(0, dc);
        if (px == 0xFFFFFFFF) return;
        var color = Color.FromRgb((byte)(px & 0xFF), (byte)((px >> 8) & 0xFF), (byte)((px >> 16) & 0xFF));
        _plate.Background = new SolidColorBrush(color);
        double light = (0.299 * color.R + 0.587 * color.G + 0.114 * color.B) / 255;
        _title.Foreground = new SolidColorBrush(light > 0.55 ? Color.FromRgb(0x1A, 0x1A, 0x1A) : Colors.White);
    }

    [DllImport("user32.dll")] private static extern nint GetDC(nint hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint hwnd, nint dc);
    [DllImport("gdi32.dll")] private static extern uint GetPixel(nint dc, int x, int y);

    protected override void OnClosed(EventArgs e)
    {
        Detach();
        base.OnClosed(e);
    }
}
