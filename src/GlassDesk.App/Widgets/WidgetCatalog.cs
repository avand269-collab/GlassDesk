using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using GlassDesk.App.Services;
using GlassDesk.Core;
using GlassDesk.Design.Controls;

namespace GlassDesk.App.Widgets;

public sealed record WidgetKind(string Id, string Title, string Category, string Size, Func<GlassPanel> Create);

/// <summary>Alle Widgets, die man auf den Schreibtisch legen kann.</summary>
public static class WidgetCatalog
{
    public static readonly IReadOnlyList<WidgetKind> All =
    [
        new("calendar", "Monat", "Kalender", "Klein", () => new CalendarWidget()),
        new("upcoming", "Nächste Termine", "Kalender", "Klein", () => new UpcomingWidget()),
        new("clock", "Uhr", "Uhr", "Klein", () => new ClockWidget()),
        new("worldclock", "Weltuhr", "Uhr", "Mittel", () => new WorldClockWidget()),
        new("weather", "Wettervorhersage", "Wetter", "Mittel", () => new WeatherWidget()),
        new("media", "Jetzt läuft", "Medien", "Mittel", () => new NowPlayingWidget()),
        new("system", "Systemauslastung", "System", "Mittel", () => new SystemWidget()),
    ];

    public static WidgetKind? Find(string id) => All.FirstOrDefault(k => k.Id == id);

    public static List<WidgetPlacement> DefaultLayout()
    {
        var list = new List<WidgetPlacement> { new() { Kind = "calendar", X = 0, Y = 0 }, new() { Kind = "worldclock", X = 190, Y = 0 } };
        double y = 190;
        if (WeatherService.IsConfigured) { list.Add(new() { Kind = "weather", X = 0, Y = y }); y += 180; }
        if (App.Settings.Features.NowPlayingWidget) list.Add(new() { Kind = "media", X = 0, Y = y });
        return list;
    }
}

/// <summary>Rahmen um ein Widget: Im Bearbeiten-Modus verschiebbar und mit Minus-Taste.</summary>
public sealed class WidgetFrame : Grid
{
    private readonly Border _cover = new() { Background = Brushes.Transparent, Visibility = Visibility.Collapsed, Cursor = Cursors.SizeAll };
    private readonly Border _minus;
    private Point _grab;
    private double _startX, _startY;
    private bool _dragging;

    public WidgetPlacement Placement { get; }
    public GlassPanel Widget { get; }
    public event Action<WidgetFrame>? RemoveRequested;
    public event Action? Moved;
    public event Action<WidgetFrame, MouseButtonEventArgs>? MenuRequested;

    public WidgetFrame(WidgetPlacement placement, GlassPanel widget)
    {
        Placement = placement;
        Widget = widget;
        Children.Add(widget);
        Children.Add(_cover);
        _minus = new Border
        {
            Width = 24, Height = 24, CornerRadius = new CornerRadius(12), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(-9, -9, 0, 0), Visibility = Visibility.Collapsed, Cursor = Cursors.Hand, Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x2B, 0x2B, 0x30)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1), ToolTip = "Widget entfernen",
            Child = new Border { Width = 10, Height = 2, CornerRadius = new CornerRadius(1), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        _minus.MouseLeftButtonDown += (_, e) => e.Handled = true;
        _minus.MouseLeftButtonUp += (_, e) => { e.Handled = true; RemoveRequested?.Invoke(this); };
        Children.Add(_minus);
        Canvas.SetLeft(this, placement.X);
        Canvas.SetTop(this, placement.Y);

        _cover.MouseLeftButtonDown += (_, e) =>
        {
            _grab = e.GetPosition((UIElement)Parent);
            _startX = Placement.X; _startY = Placement.Y;
            _dragging = true;
            _cover.CaptureMouse();
            Panel.SetZIndex(this, 5);
            e.Handled = true;
        };
        _cover.MouseMove += (_, e) =>
        {
            if (!_dragging || Parent is not FrameworkElement host) return;
            var delta = e.GetPosition(host) - _grab;
            MoveTo(Math.Clamp(_startX + delta.X, 0, Math.Max(0, host.ActualWidth - ActualWidth)), Math.Clamp(_startY + delta.Y, 0, Math.Max(0, host.ActualHeight - ActualHeight)));
        };
        _cover.MouseLeftButtonUp += (_, e) =>
        {
            if (!_dragging) return;
            _dragging = false;
            _cover.ReleaseMouseCapture();
            Panel.SetZIndex(this, 0);
            MoveTo(Math.Round(Placement.X / 8) * 8, Math.Round(Placement.Y / 8) * 8);
            e.Handled = true;
            Moved?.Invoke();
        };
        MouseRightButtonUp += (_, e) => { e.Handled = true; MenuRequested?.Invoke(this, e); };
    }

    private void MoveTo(double x, double y)
    {
        Placement.X = x; Placement.Y = y;
        Canvas.SetLeft(this, x);
        Canvas.SetTop(this, y);
    }

    public void SetEditing(bool editing)
    {
        _cover.Visibility = editing ? Visibility.Visible : Visibility.Collapsed;
        _minus.Visibility = _cover.Visibility;
    }
}

/// <summary>Die nächsten Termine aus der Kalender-App.</summary>
public sealed class UpcomingWidget : GlassPanel
{
    private readonly StackPanel _list = new();

    public UpcomingWidget()
    {
        Width = 176; Height = 176;
        CornerRadius = new CornerRadius(22);
        Padding = new Thickness(14, 12, 12, 10);
        Tag = "tile";
        Cursor = Cursors.Hand;
        Content = _list;
        Loaded += (_, _) => { CalendarStore.Changed += Build; Build(); };
        Unloaded += (_, _) => CalendarStore.Changed -= Build;
        MouseLeftButtonUp += (_, _) => Windows.CalendarWindow.Open(null);
    }

    private void Build()
    {
        var de = CultureInfo.GetCultureInfo("de-DE");
        _list.Children.Clear();
        _list.Children.Add(new TextBlock { Text = DateTime.Today.ToString("dddd", de).ToUpper(de), FontSize = 10, FontWeight = FontWeights.Bold, Opacity = 0.75 });
        _list.Children.Add(new TextBlock { Text = DateTime.Today.Day.ToString(de), FontSize = 30, FontWeight = FontWeights.Light, Margin = new Thickness(0, -3, 0, 3) });
        var next = CalendarStore.Upcoming(3);
        if (next.Count == 0) _list.Children.Add(new TextBlock { Text = "Keine Termine", FontSize = 11, Opacity = 0.7 });
        foreach (var o in next)
        {
            var bar = new Border { Width = 3, CornerRadius = new CornerRadius(1.5), Margin = new Thickness(0, 1, 6, 1), Background = new SolidColorBrush(CalendarStore.ColorOf(o.Event.Calendar)) };
            DockPanel.SetDock(bar, Dock.Left);
            string when = o.Start.Date == DateTime.Today ? (o.Event.AllDay ? "Heute" : o.Start.ToString("HH:mm")) : o.Start.ToString("ddd HH:mm", de);
            _list.Children.Add(new DockPanel
            {
                Margin = new Thickness(0, 0, 0, 5),
                Children =
                {
                    bar,
                    new StackPanel { Children =
                    {
                        new TextBlock { Text = o.Event.Title, FontSize = 11, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis },
                        new TextBlock { Text = when, FontSize = 9.5, Opacity = 0.7 },
                    } },
                },
            });
        }
    }
}

/// <summary>Große Analoguhr mit Datum.</summary>
public sealed class ClockWidget : GlassPanel
{
    public ClockWidget()
    {
        Width = 176; Height = 176;
        CornerRadius = new CornerRadius(22);
        Padding = new Thickness(14);
        Tag = "tile";
        Content = new AnalogClock(TimeZoneInfo.Local);
    }
}
