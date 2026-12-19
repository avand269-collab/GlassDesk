using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using GlassDesk.App.Services;
using GlassDesk.Design.Controls;
using GlassDesk.Design.Theming;

namespace GlassDesk.App.Widgets;

/// <summary>Monatskalender: seitlich wischen blättert, ein Klick öffnet die Kalender-App.</summary>
public sealed class CalendarWidget : GlassPanel
{
    private readonly TextBlock _month = new() { FontSize = 11, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand };
    private readonly UniformGrid _grid = new() { Columns = 7, Margin = new Thickness(0, 5, 0, 0) };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMinutes(1) };
    private readonly TranslateTransform _slide = new();
    private DateTime _today, _shown;
    private Point? _press;
    private bool _swiping;

    public DateTime ShownMonth => new(_shown.Year, _shown.Month, 1);

    public CalendarWidget()
    {
        Width = 176; Height = 176;
        CornerRadius = new CornerRadius(22);
        Padding = new Thickness(13, 10, 13, 8);
        Tag = "tile";
        Cursor = Cursors.Hand;
        _month.MouseLeftButtonUp += (_, e) => { if (_swiping) return; e.Handled = true; _shown = DateTime.Today; Build(); };
        var next = Arrow("\uE76C", 1);
        var prev = Arrow("\uE76B", -1);
        DockPanel.SetDock(next, Dock.Right);
        DockPanel.SetDock(prev, Dock.Right);
        _grid.RenderTransform = _slide;
        Content = new StackPanel { ClipToBounds = true, Children = { new DockPanel { Children = { next, prev, _month } }, _grid } };
        MouseLeftButtonDown += (_, e) => { _press = e.GetPosition(this); e.Handled = true; };
        MouseMove += OnSwipeMove;
        MouseLeftButtonUp += OnRelease;
        LostMouseCapture += (_, _) => { if (_swiping) { _swiping = false; _press = null; Animate(_slide.X); } };
        MouseWheel += (_, e) =>
        {
            if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) return;
            Step(e.Delta < 0 ? 1 : -1);
            e.Handled = true;
        };
        _timer.Tick += (_, _) => { if (DateTime.Today != _today) { _shown = DateTime.Today; Build(); } };
        Loaded += (_, _) => { _shown = DateTime.Today; Build(); _timer.Start(); CalendarStore.Changed += Build; };
        Unloaded += (_, _) => { _timer.Stop(); CalendarStore.Changed -= Build; };
    }

    private TextBlock Arrow(string glyph, int delta)
    {
        var t = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe Fluent Icons"), FontSize = 9, Padding = new Thickness(5, 3, 5, 3), Background = Brushes.Transparent, Opacity = 0.75, Cursor = Cursors.Hand };
        t.MouseLeftButtonUp += (_, e) => { if (_swiping) return; e.Handled = true; _press = null; Step(delta); };
        return t;
    }

    /// <summary>Blättert um Monate; der neue Monat gleitet von der passenden Seite herein.</summary>
    public void Step(int months)
    {
        _shown = _shown.AddMonths(months);
        Build();
        Animate(Math.Sign(months) * 60);
    }

    private void OnSwipeMove(object sender, MouseEventArgs e)
    {
        if (_press is not { } start) return;
        if (e.LeftButton != MouseButtonState.Pressed) { _press = null; return; }
        var moved = e.GetPosition(this) - start;
        if (!_swiping)
        {
            if (!SwipeScroll.IsSwipe(moved)) return;
            _swiping = true;
            CaptureMouse();
        }
        _slide.BeginAnimation(TranslateTransform.XProperty, null);
        _grid.BeginAnimation(OpacityProperty, null);
        _slide.X = moved.X * 0.6;
        _grid.Opacity = 1 - Math.Min(Math.Abs(moved.X) / 220, 0.6);
    }

    private void OnRelease(object sender, MouseButtonEventArgs e)
    {
        bool pressed = _press is not null;
        _press = null;
        if (!_swiping)
        {
            if (!pressed) return;
            e.Handled = true;
            DateTime? day = null;
            for (var d = e.OriginalSource as DependencyObject; d is Visual && !ReferenceEquals(d, this); d = VisualTreeHelper.GetParent(d))
                if (d is FrameworkElement { Tag: DateTime date }) { day = date; break; }
            Windows.CalendarWindow.Open(day);
            return;
        }
        _swiping = false;
        double moved = _slide.X / 0.6;
        ReleaseMouseCapture();
        e.Handled = true;
        if (Math.Abs(moved) >= 34) Step(moved < 0 ? 1 : -1);
        else Animate(_slide.X);
    }

    private void Animate(double fromX)
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        _slide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(fromX, 0, Motion.Normal) { EasingFunction = ease });
        _grid.BeginAnimation(OpacityProperty, new DoubleAnimation(Math.Abs(fromX) > 1 ? 0.35 : 1, 1, Motion.Normal) { EasingFunction = ease });
    }

    private void Build()
    {
        var de = CultureInfo.GetCultureInfo("de-DE");
        _today = DateTime.Today;
        _month.Text = Loc.T(_shown.ToString(_shown.Year == _today.Year ? "MMMM" : "MMM yyyy", de).ToUpper(de));
        _grid.Children.Clear();
        foreach (var d in new[] { "M", "D", "M", "D", "F", "S", "S" })
            _grid.Children.Add(new TextBlock { Text = d, FontSize = 9, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Opacity = 0.6 });
        var first = new DateTime(_shown.Year, _shown.Month, 1);
        int offset = ((int)first.DayOfWeek + 6) % 7;
        for (int i = 0; i < offset; i++) _grid.Children.Add(new TextBlock());
        int days = DateTime.DaysInMonth(_shown.Year, _shown.Month);
        var marked = CalendarStore.Between(first, first.AddDays(days)).Select(o => o.Start.Date).ToHashSet();
        for (int day = 1; day <= days; day++)
        {
            var date = first.AddDays(day - 1);
            bool today = date == _today;
            var text = new TextBlock { Text = day.ToString(de), FontSize = 9.5, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var cell = new Grid { Background = Brushes.Transparent, Tag = date };
            if (today)
            {
                text.Foreground = Brushes.Black;
                text.FontWeight = FontWeights.Bold;
                cell.Children.Add(new Ellipse { Width = 16, Height = 16, Fill = Brushes.White });
            }
            cell.Children.Add(text);
            if (marked.Contains(date) && !today)
                cell.Children.Add(new Ellipse { Width = 3, Height = 3, Fill = Brushes.White, VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center });
            _grid.Children.Add(cell);
        }
    }
}

/// <summary>Weltuhren-Widget mit analogen Uhren (Tag: hell, Nacht: dunkel).</summary>
public sealed class WorldClockWidget : GlassPanel
{
    public static readonly (string City, string ZoneId)[] DefaultZones =
    [
        ("Berlin", "W. Europe Standard Time"),
        ("New York", "Eastern Standard Time"),
        ("Tokio", "Tokyo Standard Time"),
        ("Sydney", "AUS Eastern Standard Time"),
    ];

    public WorldClockWidget()
    {
        Width = 344; Height = 176;
        CornerRadius = new CornerRadius(22);
        Padding = new Thickness(14, 18, 14, 12);
        Tag = "tile";
        var grid = new UniformGrid { Columns = 4 };
        foreach (var (city, id) in DefaultZones)
        {
            TimeZoneInfo zone;
            try { zone = TimeZoneInfo.FindSystemTimeZoneById(id); }
            catch (TimeZoneNotFoundException) { continue; }
            var offsetLabel = new TextBlock { FontSize = 10, Opacity = 0.65, HorizontalAlignment = HorizontalAlignment.Center };
            var clock = new AnalogClock(zone) { Width = 64, Height = 64 };
            clock.Ticked += () =>
            {
                var hours = (int)Math.Round((TimeZoneInfo.ConvertTime(DateTime.Now, zone) - DateTime.Now).TotalHours);
                offsetLabel.Text = Loc.T(hours == 0 ? "Heute" : $"{(hours > 0 ? "+" : "")}{hours} Std.");
            };
            grid.Children.Add(new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                Children =
                {
                    clock,
                    new TextBlock { Text = city, FontSize = 11, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 9, 0, 0) },
                    offsetLabel,
                },
            });
        }
        Content = grid;
    }
}

/// <summary>Analoguhr, die sich jede Sekunde neu zeichnet (nur solange sichtbar).</summary>
public sealed class AnalogClock : FrameworkElement
{
    private readonly TimeZoneInfo _zone;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(App.Settings.Features.ClockSeconds ? 1 : 20) };
    private static readonly Brush NightFace = Freeze(new SolidColorBrush(Color.FromArgb(0x24, 0, 0, 0)));
    private static readonly Brush DayFace = Freeze(new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)));
    private static readonly Pen Ring = FreezePen(new Pen(new SolidColorBrush(Color.FromArgb(0x59, 0xFF, 0xFF, 0xFF)), 1));
    private static readonly Brush SecondHand = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0x95, 0x00)));
    private static readonly Typeface Face = new("Segoe UI Variable Text");

    public event Action? Ticked;

    public AnalogClock(TimeZoneInfo zone)
    {
        _zone = zone;
        _timer.Tick += (_, _) => { InvalidateVisual(); Ticked?.Invoke(); };
        Loaded += (_, _) => { _timer.Start(); Ticked?.Invoke(); };
        Unloaded += (_, _) => _timer.Stop();
        IsVisibleChanged += (_, e) => { if ((bool)e.NewValue) _timer.Start(); else _timer.Stop(); };
    }

    private static Brush Freeze(Brush b) { b.Freeze(); return b; }
    private static Pen FreezePen(Pen p) { p.Freeze(); return p; }

    protected override void OnRender(DrawingContext dc)
    {
        var now = TimeZoneInfo.ConvertTime(DateTime.Now, _zone);
        bool day = now.Hour is >= 7 and < 19;
        double r = Math.Min(ActualWidth, ActualHeight) / 2;
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        var ink = Brushes.White;
        dc.DrawEllipse(day ? DayFace : NightFace, Ring, c, r - 0.5, r - 0.5);
        double pxPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        for (int i = 1; i <= 12; i++)
        {
            double a = i * Math.PI / 6;
            var p = new Point(c.X + Math.Sin(a) * r * 0.78, c.Y - Math.Cos(a) * r * 0.78);
            var ft = new FormattedText(i.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, r * 0.2, ink, pxPerDip);
            dc.DrawText(ft, new Point(p.X - ft.Width / 2, p.Y - ft.Height / 2));
        }
        void Hand(double angle, double length, double width, Brush brush)
        {
            var pen = new Pen(brush, width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            dc.DrawLine(pen, c, new Point(c.X + Math.Sin(angle) * length, c.Y - Math.Cos(angle) * length));
        }
        Hand((now.Hour % 12 + now.Minute / 60.0) * Math.PI / 6, r * 0.48, 2.4, ink);
        Hand((now.Minute + now.Second / 60.0) * Math.PI / 30, r * 0.7, 1.8, ink);
        if (App.Settings.Features.ClockSeconds) Hand(now.Second * Math.PI / 30, r * 0.76, 0.9, SecondHand);
        dc.DrawEllipse(ink, null, c, 1.8, 1.8);
    }
}
