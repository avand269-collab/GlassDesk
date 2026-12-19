using System.Globalization;
using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using GlassDesk.App.Services;
using GlassDesk.Core;
using GlassDesk.Design.Theming;
using GlassDesk.Interop;

namespace GlassDesk.App.Shell;

/// <summary>
/// Dynamic Island oben in der Mitte: zeigt Musik, Lautstärke, Termine, Mitteilungen und einen Timer.
/// Beim Überfahren klappt sie auf. Sie zeichnet nur, wenn sich wirklich etwas ändert.
/// </summary>
public sealed class DynamicIslandWindow : ShellWindow
{
    private const double WindowW = 600, WindowH = 210, ExpandedW = 430;
    private double ExpandedH = 126;
    private static readonly FontFamily Symbols = new("Segoe Fluent Icons");
    private static IslandSettings S => App.Settings.Island;

    private readonly Border _capsule = new();
    private readonly Grid _compact = new() { Margin = new Thickness(12, 0, 12, 0) };
    private readonly Grid _expanded = new() { Margin = new Thickness(18, 14, 18, 14), Opacity = 0, Visibility = Visibility.Collapsed };
    private readonly ContentControl _left = new() { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly ContentControl _right = new() { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
    private readonly TextBlock _center = new() { Foreground = Brushes.White, FontSize = 12, FontWeight = FontWeights.Medium, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(28, 0, 28, 0) };
    private readonly DispatcherTimer _hover = new() { Interval = TimeSpan.FromMilliseconds(170) };
    private readonly DispatcherTimer _leave = new() { Interval = TimeSpan.FromMilliseconds(260) };
    private readonly DispatcherTimer _transient = new();
    private readonly DispatcherTimer _minute = new() { Interval = TimeSpan.FromSeconds(30) };
    private readonly DispatcherTimer _second = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Rectangle[] _bars;
    private readonly StackPanel _equalizer;
    private IDisposable? _volume;
    private bool _usesMedia, _expandedWanted, _animating, _barsRunning;
    private double _w, _h, _vw, _vh, _targetW, _targetH;
    private TimeSpan _lastFrame;
    private (string Glyph, string Text, double? Level)? _message;
    private DateTime? _timerEnd;
    private DateTime? _stopwatch;
    private const int WM_DEVICECHANGE = 0x0219, DBT_DEVICEARRIVAL = 0x8000, DBT_DEVICEREMOVECOMPLETE = 0x8004, DBT_DEVTYP_VOLUME = 2;

    public DynamicIslandWindow(MonitorInfo monitor) : base(monitor)
    {
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        NoActivate = true;
        Title = Loc.T("GlassDesk Dynamic Island");
        FontFamily = (FontFamily)FindResource("SystemFont");
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);

        _bars = Enumerable.Range(0, 4).Select(_ => new Rectangle { Width = 2.5, Height = 13, RadiusX = 1.25, RadiusY = 1.25, Fill = Brushes.White, Margin = new Thickness(1.2, 0, 1.2, 0), RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(1, 0.4) }).ToArray();
        _equalizer = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var b in _bars) _equalizer.Children.Add(b);

        _compact.Children.Add(_center);
        _compact.Children.Add(_left);
        _compact.Children.Add(_right);
        _capsule.Child = new Grid { ClipToBounds = true, Children = { _compact, _expanded } };
        _capsule.HorizontalAlignment = HorizontalAlignment.Center;
        _capsule.VerticalAlignment = VerticalAlignment.Top;
        _capsule.Cursor = Cursors.Hand;
        _capsule.Effect = new DropShadowEffect { BlurRadius = 16, ShadowDepth = 2, Direction = 270, Opacity = 0.35, RenderingBias = RenderingBias.Performance };
        Content = new Grid { Children = { _capsule } };

        ApplyStyle();
        _w = _targetW = S.Width;
        _h = _targetH = S.Height;
        ApplySize();

        _capsule.MouseEnter += (_, _) => { _leave.Stop(); if (S.ExpandOnHover) _hover.Start(); };
        _capsule.MouseLeave += (_, _) => { _hover.Stop(); _leave.Start(); };
        // Überfahren öffnet. Ein Klick öffnet nur, wenn das Überfahren abgeschaltet ist.
        _capsule.MouseLeftButtonUp += (_, _) => { if (!S.ExpandOnHover && !_expandedWanted) SetExpanded(true); };
        _capsule.MouseRightButtonUp += (_, e) => { e.Handled = true; ShowMenu(); };
        _hover.Tick += (_, _) => { _hover.Stop(); SetExpanded(true); };
        _leave.Tick += (_, _) => { _leave.Stop(); SetExpanded(false); };
        _transient.Tick += (_, _) => { _transient.Stop(); _message = null; Refresh(); };
        _minute.Tick += (_, _) => Refresh();
        _second.Tick += (_, _) => TimerTick();
        IsVisibleChanged += (_, _) => UpdateBars();

        Loaded += (_, _) => Connect();
        Closed += (_, _) => Disconnect();
    }

    /// <summary>Rechtsklick: Timer, Stoppuhr, Einstellungen und Ausschalten – wie lange Drücken auf dem iPhone.</summary>
    private void ShowMenu()
    {
        _hover.Stop();
        var menu = new ContextMenu { PlacementTarget = _capsule, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        MenuItem Item(string header, Action click) { var mi = new MenuItem { Header = header }; mi.Click += (_, _) => click(); return mi; }
        var timer = new MenuItem { Header = "Timer" };
        foreach (int min in new[] { 1, 3, 5, 10, 15, 25, 30, 60 }) { int m = min; timer.Items.Add(Item($"{min} Minuten", () => StartTimer(m))); }
        menu.Items.Add(timer);
        menu.Items.Add(_stopwatch is null ? Item("Stoppuhr starten", StartStopwatch) : Item("Stoppuhr anhalten", StopStopwatch));
        if (_timerEnd is not null) menu.Items.Add(Item("Timer beenden", StopTimer));
        menu.Items.Add(Item("Kalender öffnen", () => Windows.CalendarWindow.Open(null)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Dynamic-Island-Einstellungen …", () => ((App)Application.Current).OpenSettings("island")));
        menu.Items.Add(Item("Dynamic Island ausschalten", TurnOff));
        menu.IsOpen = true;
    }

    /// <summary>Schaltet die Insel ab. Wieder einschalten: Menüleiste → Darstellung oder Einstellungen.</summary>
    public static void TurnOff()
    {
        App.Settings.Island.Enabled = false;
        App.SaveSettings();
        ShellHost.Current?.RefreshIsland();
        NotificationStore.Add("Dynamic Island ausgeschaltet", "Einschalten: Menüleiste → Darstellung → Dynamic Island.");
    }

    protected override nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        // USB-Stick oder Festplatte angeschlossen/entfernt – wie die Live-Meldungen auf dem iPhone
        if (msg == WM_DEVICECHANGE && lParam != 0 && (wParam == DBT_DEVICEARRIVAL || wParam == DBT_DEVICEREMOVECOMPLETE)
            && System.Runtime.InteropServices.Marshal.ReadInt32(lParam, 4) == DBT_DEVTYP_VOLUME)
        {
            int mask = System.Runtime.InteropServices.Marshal.ReadInt32(lParam, 12);
            var letters = string.Concat(Enumerable.Range(0, 26).Where(i => (mask & (1 << i)) != 0).Select(i => (char)('A' + i) + ":"));
            bool added = wParam == DBT_DEVICEARRIVAL;
            Dispatcher.BeginInvoke(() => Show("\uE88E", added ? $"Laufwerk {letters} verbunden" : $"Laufwerk {letters} entfernt", null, 4));
        }
        return 0;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        double s = Monitor.DpiScale;
        int w = (int)Math.Round(WindowW * s), h = (int)Math.Round(WindowH * s), left = Monitor.Bounds.Left + (Monitor.Width - w) / 2;
        Place(new Native.RECT { Left = left, Top = Monitor.Bounds.Top, Right = left + w, Bottom = Monitor.Bounds.Top + h }, Win.HWND_TOPMOST);
    }

    private void Connect()
    {
        if (S.ShowMedia) { MediaHub.Acquire(); MediaHub.Changed += Refresh; _usesMedia = true; }
        if (S.ShowVolume) _volume = Audio.Watch((level, muted) => Dispatcher.BeginInvoke(() => OnVolume(level, muted)));
        if (S.ShowNotifications) NotificationStore.Changed += OnNotification;
        if (S.ShowCalendar) { CalendarReminders.Due += OnReminder; CalendarStore.Changed += Refresh; }
        _minute.Start();
        Refresh();
    }

    private void Disconnect()
    {
        StopAnimation();
        _minute.Stop(); _second.Stop(); _transient.Stop(); _hover.Stop(); _leave.Stop();
        _volume?.Dispose();
        NotificationStore.Changed -= OnNotification;
        CalendarReminders.Due -= OnReminder;
        CalendarStore.Changed -= Refresh;
        if (_usesMedia) { MediaHub.Changed -= Refresh; MediaHub.Release(); }
    }

    private void ApplyStyle()
    {
        bool notch = S.Style != "Island";
        _capsule.Margin = new Thickness(0, notch ? 0 : 3, 0, 0);
        _capsule.Background = S.Glass ? new SolidColorBrush(Color.FromArgb(0xB8, 0x12, 0x14, 0x1A)) : Brushes.Black;
        _capsule.BorderThickness = S.Glass ? new Thickness(1) : new Thickness(0);
        if (S.Glass) _capsule.SetResourceReference(Border.BorderBrushProperty, "GlassHighlightBrush");
    }

    // ---------------- Ereignisse ----------------

    private void OnVolume(float level, bool muted) =>
        Show(muted ? "" : "", muted ? "Stumm" : "", muted ? 0 : level, 1.6);

    private void OnNotification()
    {
        if (NotificationStore.All.FirstOrDefault() is { } n && (DateTime.Now - n.Time).TotalSeconds < 2)
            Show("", n.Title, null, 4);
    }

    private void OnReminder(CalendarOccurrence o) => Show("", $"{o.Start:HH:mm} · {o.Event.Title}", null, 6);

    private void Show(string glyph, string text, double? level, double seconds)
    {
        _message = (glyph, text, level);
        _transient.Stop();
        _transient.Interval = TimeSpan.FromSeconds(seconds);
        _transient.Start();
        Refresh();
    }

    public void StartTimer(int minutes)
    {
        _timerEnd = DateTime.Now.AddMinutes(minutes);
        UpdateSecond();
        Refresh();
    }

    private void StopTimer() { _timerEnd = null; UpdateSecond(); Refresh(); }

    private void StartStopwatch() { _stopwatch = DateTime.Now; UpdateSecond(); Refresh(); }
    private void StopStopwatch() { _stopwatch = null; UpdateSecond(); Refresh(); }

    /// <summary>Der Sekundentakt läuft nur, solange Timer oder Stoppuhr laufen.</summary>
    private void UpdateSecond()
    {
        bool progress = _expandedWanted && MediaHub.Current is { IsPlaying: true, Duration.TotalSeconds: > 0 };
        if (_timerEnd is null && _stopwatch is null && !progress) _second.Stop();
        else _second.Start();
    }

    private string StopwatchText()
    {
        var t = DateTime.Now - (_stopwatch ?? DateTime.Now);
        return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
    }

    private void TimerTick()
    {
        if (_timerEnd is { } end && end <= DateTime.Now)
        {
            StopTimer();
            SystemSounds.Asterisk.Play();
            NotificationStore.Add("Timer", "Die Zeit ist abgelaufen.");
            Show("", "Timer abgelaufen", null, 6);
            return;
        }
        Refresh();
    }

    private string TimerText()
    {
        var left = (_timerEnd ?? DateTime.Now) - DateTime.Now;
        if (left < TimeSpan.Zero) left = TimeSpan.Zero;
        return left.TotalHours >= 1 ? left.ToString(@"h\:mm\:ss") : left.ToString(@"m\:ss");
    }

    // ---------------- Inhalt ----------------

    private static TextBlock Glyph(string g, double size = 13, double opacity = 1) => new() { Text = g, FontFamily = Symbols, FontSize = size, Foreground = Brushes.White, Opacity = opacity, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };

    private static TextBlock Label(string t, double size = 12, FontWeight? weight = null, double opacity = 1) => new() { Text = t, FontSize = size, FontWeight = weight ?? FontWeights.Normal, Opacity = opacity, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis };

    private static FrameworkElement Art(ImageSource? img, double size, double radius)
    {
        var box = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(radius), Background = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)) };
        if (img is not null) box.Background = new ImageBrush(img) { Stretch = Stretch.UniformToFill };
        else box.Child = Glyph("", size * 0.5);
        return box;
    }

    private void Refresh()
    {
        var media = S.ShowMedia ? MediaHub.Current : null;
        bool hasMedia = media is not null && !string.IsNullOrWhiteSpace(media.Title);
        var next = S.ShowCalendar ? CalendarStore.Upcoming(1, 1).FirstOrDefault(o => !o.Event.AllDay && o.Start > DateTime.Now && (o.Start - DateTime.Now).TotalMinutes <= 15) : null;
        double extra = 0;
        _left.Content = null; _right.Content = null; _center.Text = "";

        if (_message is { } m)
        {
            _left.Content = Glyph(m.Glyph);
            if (m.Level is { } level)
            {
                var fill = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left, Width = 96 * Math.Clamp(level, 0, 1) };
                _right.Content = new Border { Width = 96, Height = 4, CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)), Child = fill };
                extra = 96;
            }
            else extra = 130;
            _center.Text = Loc.T(m.Level is null ? m.Text : "");
        }
        else if (_timerEnd is not null)
        {
            _left.Content = Loc.T(Glyph(""));
            _right.Content = new TextBlock { Text = TimerText(), Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x9F, 0x0A)), FontSize = 12.5, FontWeight = FontWeights.SemiBold };
            extra = 56;
        }
        else if (_stopwatch is not null)
        {
            _left.Content = Loc.T(Glyph("\uE916"));
            _right.Content = new TextBlock { Text = StopwatchText(), Foreground = new SolidColorBrush(Color.FromRgb(0x30, 0xD1, 0x58)), FontSize = 12.5, FontWeight = FontWeights.SemiBold };
            extra = 56;
        }
        else if (hasMedia)
        {
            _left.Content = Art(media!.Artwork, Math.Max(16, S.Height - 9), 4);
            _right.Content = Loc.T(media.IsPlaying ? _equalizer : Glyph("", 10, 0.7));
            // Was gerade läuft, steht direkt in der Insel
            _center.Text = Loc.T(string.IsNullOrWhiteSpace(media.Artist) ? media.Title : $"{media.Title} – {media.Artist}");
            _center.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            extra = Math.Clamp(_center.DesiredSize.Width + 40, 90, 300);
        }
        else if (next is not null)
        {
            _left.Content = Loc.T(Glyph(""));
            _center.Text = Loc.T($"In {Math.Max(1, (int)Math.Ceiling((next.Start - DateTime.Now).TotalMinutes))} Min · {next.Event.Title}");
            extra = 140;
        }
        else if (S.ShowClockWhenIdle) _center.Text = DateTime.Now.ToString("HH:mm");

        UpdateBars();
        if (_expandedWanted) BuildExpanded();
        _targetW = _expandedWanted ? ExpandedW : S.Width + extra;
        ExpandedH = S.ShowMedia && MediaHub.Current is { } playing && !string.IsNullOrWhiteSpace(playing.Title) && _timerEnd is null && _stopwatch is null ? 150 : 126;
        _targetH = _expandedWanted ? ExpandedH : S.Height;
        StartAnimation();
    }

    private void UpdateBars()
    {
        bool run = IsVisible && !_expandedWanted && ReferenceEquals(_right.Content, _equalizer) && Motion.Enabled;
        if (run == _barsRunning) return;
        _barsRunning = run;
        for (int i = 0; i < _bars.Length; i++)
        {
            var t = (ScaleTransform)_bars[i].RenderTransform;
            if (!run) { t.BeginAnimation(ScaleTransform.ScaleYProperty, null); continue; }
            var a = new DoubleAnimation(0.28, 1, TimeSpan.FromMilliseconds(330 + i * 70)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, BeginTime = TimeSpan.FromMilliseconds(i * 55) };
            Timeline.SetDesiredFrameRate(a, 20); // reicht für die Balken und spart Grafikleistung
            t.BeginAnimation(ScaleTransform.ScaleYProperty, a);
        }
    }

    private Border IconButton(string glyph, double size, Action click, string? tip = null)
    {
        var b = new Border { Width = size + 16, Height = size + 16, CornerRadius = new CornerRadius((size + 16) / 2), Background = Brushes.Transparent, Child = Glyph(glyph, size), ToolTip = tip, Cursor = Cursors.Hand };
        b.MouseEnter += (_, _) => b.Background = new SolidColorBrush(Color.FromArgb(0x2B, 0xFF, 0xFF, 0xFF));
        b.MouseLeave += (_, _) => b.Background = Brushes.Transparent;
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; click(); };
        return b;
    }

    /// <summary>Fortschrittsbalken mit verstrichener und verbleibender Zeit.</summary>
    private static FrameworkElement Progress(MediaInfo media)
    {
        if (media.Duration <= TimeSpan.Zero) return new Border { Height = 4 };
        static string T(TimeSpan t) => t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
        var now = media.Now;
        double f = Math.Clamp(now.TotalSeconds / media.Duration.TotalSeconds, 0, 1);
        var track = new Grid { Height = 4, Margin = new Thickness(0, 7, 0, 3) };
        track.Children.Add(new Border { CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)) });
        var fill = new Border { CornerRadius = new CornerRadius(2), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left };
        track.SizeChanged += (_, _) => fill.Width = track.ActualWidth * f;
        track.Children.Add(fill);
        var times = new DockPanel();
        var right = Label("-" + T(media.Duration - now), 10, null, 0.6);
        DockPanel.SetDock(right, Dock.Right);
        times.Children.Add(right);
        times.Children.Add(Label(T(now), 10, null, 0.6));
        return new StackPanel { Width = 290, HorizontalAlignment = HorizontalAlignment.Left, Children = { track, times } };
    }

    private void BuildExpanded()
    {
        _expanded.Children.Clear();
        var media = S.ShowMedia ? MediaHub.Current : null;
        if (media is not null && !string.IsNullOrWhiteSpace(media.Title) && _timerEnd is null && _stopwatch is null)
        {
            var art = Art(media.Artwork, 72, 13);
            art.Margin = new Thickness(0, 0, 14, 0);
            DockPanel.SetDock(art, Dock.Left);
            var controls = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-7, 6, 0, 0) };
            controls.Children.Add(IconButton("", 13, () => _ = MediaHub.PreviousAsync(), "Zurück"));
            controls.Children.Add(IconButton(media.IsPlaying ? "" : "", 17, () => _ = MediaHub.PlayPauseAsync(), "Wiedergabe"));
            controls.Children.Add(IconButton("", 13, () => _ = MediaHub.NextAsync(), "Weiter"));
            _expanded.Children.Add(new DockPanel
            {
                Children =
                {
                    art,
                    new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children =
                    {
                        Label(media.Title, 14, FontWeights.SemiBold),
                        Label(string.IsNullOrWhiteSpace(media.Artist) ? media.App : media.Artist, 12, null, 0.65),
                        Progress(media),
                        controls,
                    } },
                },
            });
            return;
        }

        var de = Loc.Culture;
        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Width = 140, Margin = new Thickness(0, 0, 14, 0) };
        left.Children.Add(Label(DateTime.Now.ToString("HH:mm"), 30, FontWeights.Light));
        left.Children.Add(Label(DateTime.Now.ToString("dddd, d. MMM", de), 11.5, null, 0.65));
        DockPanel.SetDock(left, Dock.Left);
        var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        if (_timerEnd is not null)
        {
            right.Children.Add(Label("Timer läuft", 11, FontWeights.SemiBold, 0.65));
            right.Children.Add(new TextBlock { Text = TimerText(), FontSize = 26, FontWeight = FontWeights.Light, Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x9F, 0x0A)) });
            var stop = IconButton("", 11, StopTimer, "Timer beenden");
            stop.HorizontalAlignment = HorizontalAlignment.Left;
            stop.Margin = new Thickness(-7, 0, 0, 0);
            right.Children.Add(stop);
        }
        else if (_stopwatch is not null)
        {
            right.Children.Add(Label("Stoppuhr", 11, FontWeights.SemiBold, 0.65));
            right.Children.Add(new TextBlock { Text = StopwatchText(), FontSize = 26, FontWeight = FontWeights.Light, Foreground = new SolidColorBrush(Color.FromRgb(0x30, 0xD1, 0x58)) });
            var stop = IconButton("\uE711", 11, StopStopwatch, "Stoppuhr anhalten");
            stop.HorizontalAlignment = HorizontalAlignment.Left;
            stop.Margin = new Thickness(-7, 0, 0, 0);
            right.Children.Add(stop);
        }
        else
        {
            var next = S.ShowCalendar ? CalendarStore.Upcoming(1).FirstOrDefault() : null;
            var title = Label(next is null ? "Keine Termine" : next.Event.Title, 13, FontWeights.SemiBold);
            var when = Label(next is null ? "Kalender öffnen" : next.Start.ToString(next.Event.AllDay ? "ddd, d. MMM" : "ddd, HH:mm", de), 11, null, 0.65);
            var link = new StackPanel { Background = Brushes.Transparent, Children = { title, when } };
            link.MouseLeftButtonUp += (_, e) => { e.Handled = true; Windows.CalendarWindow.Open(null); };
            right.Children.Add(link);
            var timers = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 9, 0, 0) };
            foreach (int min in new[] { 1, 5, 10, 25 })
            {
                var chip = new Border { CornerRadius = new CornerRadius(11), Height = 22, Padding = new Thickness(9, 0, 9, 0), Margin = new Thickness(0, 0, 5, 0), Background = new SolidColorBrush(Color.FromArgb(0x2B, 0xFF, 0xFF, 0xFF)), Child = new TextBlock { Text = $"{min} Min", FontSize = 10.5, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center }, ToolTip = "Timer starten" };
                int value = min;
                chip.MouseLeftButtonUp += (_, e) => { e.Handled = true; StartTimer(value); };
                timers.Children.Add(chip);
            }
            var watch = new Border { CornerRadius = new CornerRadius(11), Height = 22, Padding = new Thickness(9, 0, 9, 0), Background = new SolidColorBrush(Color.FromArgb(0x2B, 0xFF, 0xFF, 0xFF)), Child = Glyph("\uE916", 11), ToolTip = "Stoppuhr starten" };
            watch.MouseLeftButtonUp += (_, e) => { e.Handled = true; StartStopwatch(); };
            timers.Children.Add(watch);
            right.Children.Add(timers);
        }
        _expanded.Children.Add(new DockPanel { Children = { left, right } });
    }

    private void SetExpanded(bool expanded)
    {
        if (_expandedWanted == expanded) return;
        _expandedWanted = expanded;
        UpdateSecond();
        _expanded.Visibility = Visibility.Visible;
        Refresh();
    }

    // ---------------- Federanimation (läuft nur während einer Änderung) ----------------

    private void StartAnimation()
    {
        if (!Motion.Enabled) { _w = _targetW; _h = _targetH; ApplySize(); return; }
        if (_animating) return;
        _animating = true;
        _lastFrame = TimeSpan.Zero;
        CompositionTarget.Rendering += OnFrame;
    }

    private void StopAnimation()
    {
        if (!_animating) return;
        _animating = false;
        CompositionTarget.Rendering -= OnFrame;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var t = ((RenderingEventArgs)e).RenderingTime;
        if (t == _lastFrame) return;
        double dt = _lastFrame == TimeSpan.Zero ? 1 / 120.0 : Math.Clamp((t - _lastFrame).TotalSeconds, 0.001, 0.033);
        _lastFrame = t;
        const double stiffness = 300, damping = 26;
        _vw += ((_targetW - _w) * stiffness - _vw * damping) * dt;
        _vh += ((_targetH - _h) * stiffness - _vh * damping) * dt;
        _w += _vw * dt;
        _h += _vh * dt;
        if (Math.Abs(_targetW - _w) < 0.3 && Math.Abs(_targetH - _h) < 0.3 && Math.Abs(_vw) < 4 && Math.Abs(_vh) < 4)
        {
            _w = _targetW; _h = _targetH; _vw = _vh = 0;
            StopAnimation();
        }
        ApplySize();
    }

    private void ApplySize()
    {
        _capsule.Width = Math.Max(20, _w);
        _capsule.Height = Math.Max(14, _h);
        double p = Math.Clamp((_h - S.Height) / Math.Max(1, ExpandedH - S.Height), 0, 1);
        double r = S.Height * 0.46 + (26 - S.Height * 0.46) * p;
        _capsule.CornerRadius = S.Style == "Island" ? new CornerRadius(r) : new CornerRadius(0, 0, r, r);
        _compact.Opacity = Math.Max(0, 1 - p * 2.4);
        _compact.Visibility = p > 0.5 ? Visibility.Collapsed : Visibility.Visible;
        _expanded.Opacity = Math.Clamp((p - 0.45) * 2, 0, 1);
        _expanded.Visibility = p < 0.05 && !_expandedWanted ? Visibility.Collapsed : Visibility.Visible;
    }
}
