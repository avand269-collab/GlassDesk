using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using GlassDesk.App.Services;
using GlassDesk.Core;
using GlassDesk.Design.Controls;
using GlassDesk.Interop;
using Windows.Devices.Bluetooth;

namespace GlassDesk.App.Shell;

/// <summary>
/// Karte, die beim Öffnen des Case unten aufgleitet – wie auf iPhone und iPad:
/// Name, Bild, Akku für links, rechts und Case, darunter ein großer „Verbinden“-Knopf.
/// </summary>
public sealed class AirPodsWindow : GlassWindow
{
    private static AirPodsWindow? _open;

    private readonly TextBlock _title = new() { FontSize = 19, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 2, 0, 0) };
    private readonly StackPanel _batteries = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 16, 0, 0) };
    private readonly Button _action = new() { Height = 44, Margin = new Thickness(0, 20, 0, 0), FontSize = 14, FontWeight = FontWeights.SemiBold };
    private readonly TextBlock _hint = new() { FontSize = 11.5, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 10, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly DispatcherTimer _idle = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DateTime _openedAt = DateTime.UtcNow;
    private PodStatus _status;
    private BluetoothDevice? _device;
    private bool _busy, _closing;

    private AirPodsWindow(PodStatus status)
    {
        _status = status;
        Title = status.Model;
        ShowInSwitcher = false;
        ShowActivated = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.Height;
        Width = 380;
        WindowCornerRadius = new CornerRadius(36);

        var close = new Button { Width = 28, Height = 28, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Content = "\uE711", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 10, ToolTip = "Schließen" };
        close.SetResourceReference(StyleProperty, "GlassCircleButton");
        close.Click += (_, _) => Dismiss();

        _hint.SetResourceReference(TextBlock.ForegroundProperty, "LabelSecondaryBrush");
        _action.SetResourceReference(StyleProperty, "AccentButton");
        _action.Click += async (_, _) => await ActAsync();

        var body = new StackPanel { Margin = new Thickness(24, 18, 24, 22) };
        body.Children.Add(_title);
        body.Children.Add(Illustration(status.IsHeadphone));
        body.Children.Add(_batteries);
        body.Children.Add(_action);
        body.Children.Add(_hint);
        Content = new Grid { Children = { body, new Border { Margin = new Thickness(0, 14, 14, 0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Child = close } } };

        _idle.Tick += (_, _) =>
        {
            // Case zu oder weggelegt: keine Meldungen mehr → Karte schließen
            var last = AirPodsService.Current?.Seen ?? _status.Seen;
            if ((DateTime.UtcNow - last).TotalSeconds > 10 || (DateTime.UtcNow - _openedAt).TotalSeconds > 40) Dismiss();
        };
        AirPodsService.Updated += OnUpdated;
        Closed += (_, _) => { AirPodsService.Updated -= OnUpdated; _idle.Stop(); if (_open == this) _open = null; };
        Render();
    }

    /// <summary>Schließt die Karte (Deckel zu). true, wenn eine offen war.</summary>
    public static bool CloseOpen()
    {
        if (_open is not { } w || (DateTime.UtcNow - w._openedAt).TotalSeconds < 2) return false;
        w.Dismiss();
        return true;
    }

    /// <summary>Zeigt die Karte (oder aktualisiert eine offene).</summary>
    public static void ShowFor(PodStatus status)
    {
        if (_open is { } w) { w._status = status; w.Render(); return; }
        _open = new AirPodsWindow(status);
        _open.Appear();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var h = new WindowInteropHelper(this).Handle;
        WindowStyles.SetToolWindow(h, true);
        WindowStyles.SetNoActivate(h, true);
    }

    private async void Appear()
    {
        var work = SystemParameters.WorkArea;
        Left = work.Left + (work.Width - Width) / 2;
        Top = work.Bottom;
        Opacity = 0;
        Show();
        UpdateLayout();
        double target = work.Bottom - ActualHeight - 96; // über dem Dock
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        BeginAnimation(TopProperty, new DoubleAnimation(work.Bottom - ActualHeight / 2, target, TimeSpan.FromMilliseconds(420)) { EasingFunction = new BackEase { Amplitude = 0.25, EasingMode = EasingMode.EaseOut } });
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)) { EasingFunction = ease });
        _idle.Start();

        _device = await AirPodsService.FindPairedAsync(_status.Model);
        if (_device is not null) _device.ConnectionStatusChanged += (_, _) => Dispatcher.BeginInvoke(Render);
        Render();
        if (_device is not null && !AirPodsService.IsConnected(_device) && App.Settings.Features.AirPodsAutoConnect) await ActAsync();
    }

    private void Dismiss()
    {
        if (_closing) return;
        _closing = true;
        _idle.Stop();
        var fade = new DoubleAnimation(Opacity, 0, TimeSpan.FromMilliseconds(220));
        fade.Completed += (_, _) => Close();
        BeginAnimation(TopProperty, new DoubleAnimation(Top, Top + 40, TimeSpan.FromMilliseconds(220)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } });
        BeginAnimation(OpacityProperty, fade);
    }

    private void OnUpdated(PodStatus s) { _status = s; Render(); }

    private async Task ActAsync()
    {
        if (_busy) return;
        if (_device is null)
        {
            ShellActions.Launch("ms-settings:bluetooth");
            Dismiss();
            return;
        }
        if (AirPodsService.IsConnected(_device)) { Dismiss(); return; }
        _busy = true;
        Render();
        bool sent = await AirPodsService.ConnectAsync(_device);
        // Windows braucht ein paar Sekunden, bis das Audiogerät steht
        for (int i = 0; i < 16 && sent && !AirPodsService.IsConnected(_device); i++) await Task.Delay(500);
        _busy = false;
        Render();
        if (AirPodsService.IsConnected(_device)) { Log.Info($"{_device.Name} verbunden"); await Task.Delay(1800); Dismiss(); }
        else _hint.Text = "Verbinden hat nicht geklappt. Lege die AirPods kurz ins Case und versuche es noch einmal.";
    }

    private void Render()
    {
        _title.Text = _device?.Name is { Length: > 0 } n ? n : _status.Model;
        _batteries.Children.Clear();
        if (_status.IsHeadphone) _batteries.Children.Add(Gauge(_status.Left.Percent is not null ? _status.Left : _status.Right, ""));
        else
        {
            if (_status.Left.Percent is not null || _status.Right.Percent is null) _batteries.Children.Add(Gauge(_status.Left, "Links"));
            if (_status.Right.Percent is not null) _batteries.Children.Add(Gauge(_status.Right, "Rechts"));
            if (_status.Case.Percent is not null) _batteries.Children.Add(Gauge(_status.Case, "Case"));
        }

        bool connected = AirPodsService.IsConnected(_device);
        _action.IsEnabled = !_busy;
        _action.Content = Loc.T(_busy ? "Wird verbunden …" : connected ? "Fertig" : _device is null ? "Koppeln …" : "Verbinden");
        _hint.Text = connected ? "Verbunden mit diesem PC."
            : _device is null ? "Halte die Taste hinten am Case gedrückt, bis das Licht weiß blinkt, und kopple sie einmal in den Bluetooth-Einstellungen."
            : "";
    }

    // ---------------------------------------------------------------- Zeichnungen

    /// <summary>Akku-Ring mit Prozentzahl, wie im Batterie-Widget von iOS.</summary>
    private static FrameworkElement Gauge(Battery b, string label)
    {
        const double size = 54, stroke = 5;
        double share = (b.Percent ?? 0) / 100.0;
        var color = b.Charging ? Color.FromRgb(0x30, 0xD1, 0x58) : share <= 0.2 ? Color.FromRgb(0xFF, 0x45, 0x3A) : Color.FromRgb(0x30, 0xD1, 0x58);

        var track = new Ellipse { Width = size, Height = size, StrokeThickness = stroke };
        track.SetResourceReference(Shape.StrokeProperty, "SeparatorBrush");
        var ring = new Path { Stroke = new SolidColorBrush(color), StrokeThickness = stroke, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Data = Arc(size, stroke, share) };
        var center = new TextBlock
        {
            Text = b.Charging ? "\uE945" : "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 16,
            Foreground = new SolidColorBrush(color), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        var percent = new TextBlock { Text = b.Percent is { } p ? $"{p} %" : "–", FontSize = 13, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) };
        var caption = new TextBlock { Text = label, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center };
        caption.SetResourceReference(TextBlock.ForegroundProperty, "LabelSecondaryBrush");
        return new StackPanel
        {
            Margin = new Thickness(14, 0, 14, 0),
            Children = { new Grid { Width = size, Height = size, Children = { track, ring, center } }, percent, caption },
        };
    }

    private static Geometry Arc(double size, double stroke, double share)
    {
        if (share <= 0) return Geometry.Empty;
        double r = (size - stroke) / 2, c = size / 2;
        if (share >= 0.999) return new EllipseGeometry(new Point(c, c), r, r);
        double angle = share * 2 * Math.PI;
        var start = new Point(c, c - r);
        var end = new Point(c + r * Math.Sin(angle), c - r * Math.Cos(angle));
        var fig = new PathFigure { StartPoint = start, IsClosed = false };
        fig.Segments.Add(new ArcSegment(end, new Size(r, r), 0, share > 0.5, SweepDirection.Clockwise, true));
        return new PathGeometry([fig]);
    }

    /// <summary>Schlichte, selbst gezeichnete Kopfhörer – kein Apple-Bild.</summary>
    private static FrameworkElement Illustration(bool headphone)
    {
        var white = new LinearGradientBrush(Color.FromRgb(0xFF, 0xFF, 0xFF), Color.FromRgb(0xDD, 0xDF, 0xE4), 90);
        var edge = new SolidColorBrush(Color.FromArgb(0x40, 0x00, 0x00, 0x00));
        var canvas = new Canvas { Width = 170, Height = 120, Margin = new Thickness(0, 14, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
        if (headphone)
        {
            canvas.Children.Add(Place(new Path { Data = Geometry.Parse("M 30,80 C 30,10 140,10 140,80"), Stroke = white, StrokeThickness = 10, StrokeEndLineCap = PenLineCap.Round, StrokeStartLineCap = PenLineCap.Round }, 0, 0));
            canvas.Children.Add(Place(new Rectangle { Width = 34, Height = 52, RadiusX = 14, RadiusY = 14, Fill = white, Stroke = edge, StrokeThickness = 0.8 }, 14, 62));
            canvas.Children.Add(Place(new Rectangle { Width = 34, Height = 52, RadiusX = 14, RadiusY = 14, Fill = white, Stroke = edge, StrokeThickness = 0.8 }, 122, 62));
            return canvas;
        }
        // Case mit Deckel, zwei Stöpsel darüber
        canvas.Children.Add(Place(new Rectangle { Width = 112, Height = 74, RadiusX = 30, RadiusY = 30, Fill = white, Stroke = edge, StrokeThickness = 0.8 }, 29, 44));
        canvas.Children.Add(Place(new Rectangle { Width = 112, Height = 1, Fill = edge }, 29, 66));
        canvas.Children.Add(Place(new Ellipse { Width = 7, Height = 7, Fill = new SolidColorBrush(Color.FromRgb(0x30, 0xD1, 0x58)) }, 81.5, 80));
        foreach (var (x, flip) in new[] { (50.0, false), (98.0, true) })
        {
            var pod = new Canvas { Width = 22, Height = 50 };
            pod.Children.Add(Place(new Ellipse { Width = 22, Height = 22, Fill = white, Stroke = edge, StrokeThickness = 0.8 }, 0, 0));
            pod.Children.Add(Place(new Rectangle { Width = 9, Height = 34, RadiusX = 4.5, RadiusY = 4.5, Fill = white, Stroke = edge, StrokeThickness = 0.8 }, flip ? 2 : 11, 15));
            pod.Children.Add(Place(new Ellipse { Width = 6, Height = 6, Fill = new SolidColorBrush(Color.FromRgb(0x2C, 0x2C, 0x2E)) }, flip ? 3 : 13, 7));
            canvas.Children.Add(Place(pod, x, 4));
        }
        return canvas;
    }

    private static UIElement Place(UIElement e, double x, double y) { Canvas.SetLeft(e, x); Canvas.SetTop(e, y); return e; }
}
