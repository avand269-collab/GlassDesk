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
    private const double WindowW = 600, WindowH = 320, ExpandedW = 430;
    private double ExpandedH = 126;
    private static readonly FontFamily Symbols = new("Segoe Fluent Icons");
    private static IslandSettings S => App.Settings.Island;

    private readonly Border _capsule = new();
    private readonly DropShadowEffect _shadow = new() { BlurRadius = 16, ShadowDepth = 2, Direction = 270, Opacity = 0.35, RenderingBias = RenderingBias.Performance };
    private readonly ScaleTransform _expandedScale = new(0.94, 0.94);
    /// <summary>Liquid Glass: unscharfer Ausschnitt vom Hintergrundbild genau hinter der Insel, darüber eine dunkle Tönung.</summary>
    private readonly ImageBrush _glassBrush = new() { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.RelativeToBoundingBox };
    private readonly Border _glassTint = new() { IsHitTestVisible = false };
    private readonly Grid _compact = new() { Margin = new Thickness(12, 0, 12, 0) };
    private readonly Grid _expanded = new() { Margin = new Thickness(18, 14, 18, 14), Opacity = 0, Visibility = Visibility.Collapsed };
    private readonly ContentControl _left = new() { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly ContentControl _right = new() { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
    private readonly TextBlock _center = new() { Foreground = Brushes.White, FontSize = 12, FontWeight = FontWeights.Medium, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(28, 0, 28, 0) };
    // Kurze Verzögerung, damit ein Vorbeifahren nicht gleich aufklappt – aber spürbar sofort
    private readonly DispatcherTimer _hover = new() { Interval = TimeSpan.FromMilliseconds(70) };
    private readonly DispatcherTimer _leave = new() { Interval = TimeSpan.FromMilliseconds(320) };
    /// <summary>
    /// Nähe-Bereich: Kommt die Maus in die Nähe der Insel, wird die große Ansicht schon vorher aufgebaut –
    /// dann ist das Aufklappen flüssig. Ist sie weit weg, wird nichts vorbereitet und nichts gehalten.
    /// Nur Abfragen der Mausposition, kein Maus-Hook.
    /// </summary>
    private readonly DispatcherTimer _near = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private bool _isNear;
    /// <summary>Was die große Ansicht gerade zeigt – ändert es sich, wird sie neu aufgebaut.</summary>
    private string? _builtKey;
    /// <summary>Ablage: Dateien auf die Insel ziehen, später wieder herausziehen oder öffnen (wie bei Notch-Apps).</summary>
    private readonly List<string> _shelf = new();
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
        _capsule.Child = new Grid { ClipToBounds = true, Children = { _glassTint, _compact, _expanded } };
        WallpaperService.Changed += ApplyStyle;
        Closed += (_, _) => WallpaperService.Changed -= ApplyStyle;
        _capsule.HorizontalAlignment = HorizontalAlignment.Center;
        _capsule.VerticalAlignment = VerticalAlignment.Top;
        _capsule.Cursor = Cursors.Hand;
        _capsule.Effect = _shadow;
        // Flüssige Animation: Inhalte werden einmal als Bild gezeichnet und beim Auf- und Zuklappen nur
        // noch eingeblendet und leicht skaliert – nichts wird pro Bild neu angeordnet.
        _expanded.HorizontalAlignment = HorizontalAlignment.Left;
        _expanded.VerticalAlignment = VerticalAlignment.Top;
        _expanded.Width = ExpandedW - 36;
        _expanded.RenderTransformOrigin = new Point(0.5, 0);
        _expanded.RenderTransform = _expandedScale;
        _expanded.CacheMode = new BitmapCache(Monitor.DpiScale);
        _compact.CacheMode = new BitmapCache(Monitor.DpiScale);
        Content = new Grid { Children = { _capsule } };

        ApplyStyle();
        _w = _targetW = S.Width;
        _h = _targetH = S.Height;
        ApplySize();

        _capsule.MouseEnter += (_, _) => { _leave.Stop(); if (S.ExpandOnHover) _hover.Start(); };
        _capsule.MouseLeave += (_, _) => { _hover.Stop(); _leave.Start(); };
        // Mausrad auf der Insel: zwischen Apps mit Medien wechseln
        _capsule.MouseWheel += (_, e) => { if (MediaHub.Current is { Count: > 1 }) { _ = MediaHub.SwitchAsync(e.Delta < 0 ? 1 : -1); e.Handled = true; } };
        // Überfahren öffnet. Ein Klick öffnet nur, wenn das Überfahren abgeschaltet ist.
        _capsule.MouseLeftButtonUp += (_, _) => { if (!S.ExpandOnHover && !_expandedWanted) SetExpanded(true); };
        _capsule.MouseRightButtonUp += (_, e) => { e.Handled = true; ShowMenu(); };
        // Dateien auf die Insel ziehen: sie klappt auf und legt die Dateien in die Ablage
        _capsule.AllowDrop = true;
        _capsule.DragEnter += (_, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) { _leave.Stop(); SetExpanded(true); } };
        _capsule.DragOver += (_, e) => { e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Link : DragDropEffects.None; e.Handled = true; };
        _capsule.Drop += (_, e) =>
        {
            if (e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
            foreach (var f in files) if (!_shelf.Contains(f, StringComparer.OrdinalIgnoreCase)) _shelf.Add(f);
            e.Handled = true;
            Refresh();
        };
        _capsule.DragLeave += (_, _) => _leave.Start();
        _hover.Tick += (_, _) => { _hover.Stop(); SetExpanded(true); };
        _near.Tick += (_, _) => CheckNear();
        _near.Start();
        Closed += (_, _) => _near.Stop();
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
        if (S.Glass)
        {
            // Echtes Glas: Hintergrundbild unscharf durchscheinen lassen, dunkel getönt, mit hellem Rand oben
            try { _glassBrush.ImageSource = WallpaperService.Get(Monitor.Width, Monitor.Height).Glass; } catch (Exception) { _glassBrush.ImageSource = null; }
            _capsule.Background = _glassBrush.ImageSource is null ? new SolidColorBrush(Color.FromArgb(0xB8, 0x12, 0x14, 0x1A)) : _glassBrush;
            _glassTint.Background = new LinearGradientBrush(Color.FromArgb(0x9C, 0x10, 0x12, 0x18), Color.FromArgb(0xC8, 0x08, 0x09, 0x0C), 90);
            _glassTint.BorderBrush = new LinearGradientBrush(Color.FromArgb(0x70, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF), 90);
            _glassTint.BorderThickness = new Thickness(1);
            _capsule.BorderThickness = new Thickness(0);
        }
        else
        {
            _capsule.Background = Brushes.Black;
            _glassTint.Background = null;
            _glassTint.BorderThickness = new Thickness(0);
            _capsule.BorderThickness = new Thickness(0);
        }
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
        // Nur neu aufbauen, wenn sich wirklich etwas geändert hat – sonst läuft nur die Zeitleiste weiter
        if (_expandedWanted)
        {
            if (ExpandedKey() != _builtKey) BuildExpanded();
            else _liveProgress?.Invoke();
        }
        _targetW = _expandedWanted ? ExpandedW : S.Width + extra;
        ExpandedH = S.ShowMedia && MediaHub.Current is { } playing && !string.IsNullOrWhiteSpace(playing.Title) && _timerEnd is null && _stopwatch is null ? 220 + (_shelf.Count > 0 ? 44 : 0)
            : 170 + (_shelf.Count > 0 ? 44 : 0);
        _targetH = _expandedWanted ? ExpandedH : S.Height;
        _expanded.Height = ExpandedH - 28;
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

    /// <summary>Hält die Zeitleiste aktuell, ohne die Ansicht neu aufzubauen.</summary>
    private Action? _liveProgress;

    /// <summary>
    /// Zeitleiste mit verstrichener und verbleibender Zeit. Erlaubt die App das Spulen, kann man klicken
    /// oder ziehen – beim Loslassen springt die App an die Stelle.
    /// </summary>
    private FrameworkElement Progress(MediaInfo media)
    {
        _liveProgress = null;
        if (media.Duration <= TimeSpan.Zero) return new Border { Height = 4 };
        static string T(TimeSpan t) => t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
        var duration = media.Duration;
        var track = new Grid { Height = 14, Background = Brushes.Transparent, Margin = new Thickness(0, 2, 0, -2) };
        track.Children.Add(new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)) });
        var fill = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left };
        track.Children.Add(fill);
        var left = Label("", 10, null, 0.6);
        var right = Label("", 10, null, 0.6);
        void Show(double x)
        {
            fill.Width = Math.Max(0, track.ActualWidth * x);
            var at = TimeSpan.FromSeconds(duration.TotalSeconds * x);
            left.Text = T(at);
            right.Text = "-" + T(duration - at);
        }
        double Now() => MediaHub.Current is { } m && m.Title == media.Title && m.Duration > TimeSpan.Zero
            ? Math.Clamp(m.Now.TotalSeconds / m.Duration.TotalSeconds, 0, 1) : Math.Clamp(media.Now.TotalSeconds / duration.TotalSeconds, 0, 1);
        track.SizeChanged += (_, _) => Show(Now());
        Show(Now());
        _liveProgress = () => { if (!track.IsMouseCaptured) Show(Now()); };
        if (media.CanSeek)
        {
            track.Cursor = Cursors.Hand;
            double Frac(MouseEventArgs e) => Math.Clamp(e.GetPosition(track).X / Math.Max(1, track.ActualWidth), 0, 1);
            track.MouseLeftButtonDown += (_, e) => { track.CaptureMouse(); Show(Frac(e)); e.Handled = true; };
            track.MouseMove += (_, e) => { if (track.IsMouseCaptured) Show(Frac(e)); };
            track.MouseLeftButtonUp += (_, e) =>
            {
                if (!track.IsMouseCaptured) return;
                track.ReleaseMouseCapture();
                _ = MediaHub.SeekAsync(TimeSpan.FromSeconds(duration.TotalSeconds * Frac(e)));
                e.Handled = true;
            };
        }
        var times = new DockPanel();
        DockPanel.SetDock(right, Dock.Right);
        times.Children.Add(right);
        times.Children.Add(left);
        return new StackPanel { Width = 290, HorizontalAlignment = HorizontalAlignment.Left, Children = { track, times } };
    }

    /// <summary>Lautstärke von Windows direkt in der Insel.</summary>
    private static FrameworkElement VolumeRow()
    {
        var level = GlassDesk.Interop.Audio.Get()?.level ?? 0.5f;
        var slider = new Slider { Minimum = 0, Maximum = 1, Value = level, Width = 150, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
        slider.ValueChanged += (_, e) => GlassDesk.Interop.Audio.SetLevel((float)e.NewValue);
        return new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 0, 0, 0), Children = { Glyph("\uE767", 11), slider } };
    }

    private string ExpandedKey()
    {
        var m = S.ShowMedia ? MediaHub.Current : null;
        string media = m is null || string.IsNullOrWhiteSpace(m.Title) ? "" : $"{m.Title}|{m.Artist}|{m.App}|{m.IsPlaying}|{m.Index}/{m.Count}|{m.CanSeek}|{m.Duration}|{m.Artwork?.GetHashCode()}";
        string timer = _timerEnd is not null ? "T" + TimerText() : _stopwatch is not null ? "S" + StopwatchText() : "";
        bool muted = GlassDesk.Interop.Audio.Get()?.muted == true;
        return $"{media}#{timer}#{DateTime.Now:HH:mm}#{_shelf.Count}#{muted}";
    }

    private void BuildExpanded()
    {
        // Nicht neu bauen, während man spult oder die Lautstärke zieht
        if (_expanded.IsMouseCaptureWithin) return;
        _builtKey = ExpandedKey();
        _liveProgress = null;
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
            controls.Children.Add(VolumeRow());
            // Mehrere Apps spielen Medien: mit den Pfeilen wechseln, welche gesteuert wird
            var sourceLabel = Label(media.Count > 1 ? $"{media.App}  ·  {media.Index + 1}/{media.Count}" : media.App, 10, FontWeights.SemiBold, 0.5);
            FrameworkElement source = sourceLabel;
            if (media.Count > 1)
            {
                var prev = IconButton("\uE76B", 9, () => _ = MediaHub.SwitchAsync(-1), "Andere App");
                var next = IconButton("\uE76C", 9, () => _ = MediaHub.SwitchAsync(1), "Andere App");
                prev.Margin = new Thickness(-8, -6, -2, -6);
                next.Margin = new Thickness(-2, -6, 0, -6);
                sourceLabel.VerticalAlignment = VerticalAlignment.Center;
                source = new StackPanel { Orientation = Orientation.Horizontal, Children = { prev, sourceLabel, next } };
            }
            _expanded.Children.Add(new DockPanel
            {
                Children =
                {
                    art,
                    new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children =
                    {
                        source,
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
        var page = new StackPanel();
        page.Children.Add(new DockPanel { Children = { left, right } });
        page.Children.Add(QuickActions());
        if (_shelf.Count > 0) page.Children.Add(Shelf());
        _expanded.Children.Add(page);
    }

    /// <summary>Schnellaktionen: Bildschirmfoto, Ton aus, Rechner, Explore 26, PC sperren.</summary>
    private FrameworkElement QuickActions()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-4, 12, 0, 0) };
        FrameworkElement Action(string glyph, string tip, Action click, bool active = false)
        {
            var b = new Border
            {
                Width = 38, Height = 30, CornerRadius = new CornerRadius(15), Margin = new Thickness(4, 0, 4, 0), Cursor = Cursors.Hand, ToolTip = Loc.T(tip),
                Background = new SolidColorBrush(active ? Color.FromArgb(0xFF, 0x0A, 0x84, 0xFF) : Color.FromArgb(0x2B, 0xFF, 0xFF, 0xFF)),
                Child = Glyph(glyph, 13),
            };
            var normal = b.Background;
            b.MouseEnter += (_, _) => { if (!active) b.Background = new SolidColorBrush(Color.FromArgb(0x45, 0xFF, 0xFF, 0xFF)); };
            b.MouseLeave += (_, _) => b.Background = normal;
            b.MouseLeftButtonUp += (_, e) => { e.Handled = true; click(); };
            return b;
        }
        bool muted = GlassDesk.Interop.Audio.Get()?.muted == true;
        row.Children.Add(Action("\uE722", "Bildschirmfoto", () => { SetExpanded(false); ShellActions.Launch("ms-screenclip:"); }));
        row.Children.Add(Action(muted ? "\uE74F" : "\uE767", muted ? "Ton einschalten" : "Ton ausschalten", () => { GlassDesk.Interop.Audio.SetMute(!muted); Refresh(); }, muted));
        row.Children.Add(Action("\uE8EF", "Rechner", () => { SetExpanded(false); ShellActions.Launch("calc.exe"); }));
        row.Children.Add(Action("\uE8B7", "Explore 26", () => { SetExpanded(false); Finder.FinderWindow.OpenNew(null); }));
        row.Children.Add(Action("\uE787", "Kalender", () => { SetExpanded(false); Windows.CalendarWindow.Open(null); }));
        row.Children.Add(Action("\uE72E", "PC sperren", () => { SetExpanded(false); Win.LockWorkStation(); }));
        row.Children.Add(Action("\uE713", "Einstellungen", () => { SetExpanded(false); ((App)Application.Current).OpenSettings("island"); }));
        var hint = Label(_shelf.Count == 0 ? "Dateien hierher ziehen = Ablage" : "", 10, null, 0.45);
        hint.VerticalAlignment = VerticalAlignment.Center;
        hint.Margin = new Thickness(6, 0, 0, 0); hint.MaxWidth = 70; hint.TextWrapping = TextWrapping.Wrap;
        row.Children.Add(hint);
        return row;
    }

    private static async Task LoadIcon(Image target, string path)
    {
        try { target.Source = await IconService.GetFileIcon(path, System.IO.Directory.Exists(path)); } catch { }
    }

    /// <summary>Ablage: abgelegte Dateien als kleine Kärtchen – Klick öffnet, Ziehen nimmt sie wieder heraus.</summary>
    private FrameworkElement Shelf()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        foreach (var path in _shelf.Take(5))
        {
            var p = path;
            var chip = new Border
            {
                Height = 32, MaxWidth = 120, CornerRadius = new CornerRadius(8), Padding = new Thickness(6, 0, 8, 0), Margin = new Thickness(0, 0, 6, 0),
                Background = new SolidColorBrush(Color.FromArgb(0x2B, 0xFF, 0xFF, 0xFF)), Cursor = Cursors.Hand, ToolTip = p,
            };
            var icon = new Image { Width = 20, Height = 20, Margin = new Thickness(0, 0, 6, 0) };
            _ = LoadIcon(icon, p);
            chip.Child = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Children = { icon, Label(System.IO.Path.GetFileName(p), 11) } };
            Point? down = null;
            chip.MouseLeftButtonDown += (_, e) => { down = e.GetPosition(chip); e.Handled = true; };
            chip.MouseMove += (_, e) =>
            {
                if (down is not { } d || e.LeftButton != MouseButtonState.Pressed || (e.GetPosition(chip) - d).Length < 6) return;
                down = null;
                var data = new DataObject(DataFormats.FileDrop, new[] { p });
                if (DragDrop.DoDragDrop(chip, data, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link) != DragDropEffects.None)
                { _shelf.Remove(p); Refresh(); }
            };
            chip.MouseLeftButtonUp += (_, e) => { if (down is null) return; down = null; e.Handled = true; ShellActions.OpenFile(p); };
            chip.MouseRightButtonUp += (_, e) => { e.Handled = true; _shelf.Remove(p); Refresh(); };
            row.Children.Add(chip);
        }
        if (_shelf.Count > 5) row.Children.Add(Label($"+{_shelf.Count - 5}", 11, null, 0.6));
        var clear = IconButton("\uE711", 9, () => { _shelf.Clear(); Refresh(); }, "Ablage leeren");
        clear.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(clear);
        return row;
    }

    private void CheckNear()
    {
        if (!IsVisible || _expandedWanted || !Win.GetCursorPos(out var p)) return;
        double sc = Monitor.DpiScale;
        double cx = Monitor.Bounds.Left + Monitor.Width / 2.0, halfW = ExpandedW * sc / 2, bottom = Monitor.Bounds.Top + (ExpandedH + 40) * sc;
        bool near = p.X > cx - halfW - 120 * sc && p.X < cx + halfW + 120 * sc && p.Y >= Monitor.Bounds.Top - 2 && p.Y < bottom + 80 * sc;
        if (near == _isNear) return;
        _isNear = near;
        if (near)
        {
            if (ExpandedKey() != _builtKey) BuildExpanded();
        }
        else if (!_expandedWanted)
        {
            _expanded.Children.Clear(); // weit weg: vorbereitete Ansicht wieder freigeben
            _builtKey = null;
            _liveProgress = null;
        }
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
        _capsule.Effect = null; // Schatten-Effekt würde jedes Bild komplett neu berechnen
        CompositionTarget.Rendering += OnFrame;
    }

    private void StopAnimation()
    {
        if (!_animating) return;
        _animating = false;
        CompositionTarget.Rendering -= OnFrame;
        _capsule.Effect = _shadow;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var t = ((RenderingEventArgs)e).RenderingTime;
        if (t == _lastFrame) return;
        double dt = _lastFrame == TimeSpan.Zero ? 1 / 120.0 : Math.Clamp((t - _lastFrame).TotalSeconds, 0.001, 0.033);
        _lastFrame = t;
        // Leicht nachfedernd wie bei macOS/iOS (Dämpfung etwas unter kritisch)
        const double stiffness = 420, damping = 32;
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
        _glassTint.CornerRadius = _capsule.CornerRadius;
        if (S.Glass && Monitor.Width > 0)
        {
            // Ausschnitt des Hintergrunds, der genau hinter der Insel liegt (Insel sitzt oben mittig)
            double sc = Monitor.DpiScale, w = _capsule.Width * sc, h = _capsule.Height * sc;
            _glassBrush.Viewbox = new Rect((Monitor.Width - w) / 2 / Monitor.Width, _capsule.Margin.Top * sc / Monitor.Height, w / Monitor.Width, h / Monitor.Height);
        }
        _compact.Opacity = Math.Max(0, 1 - p * 2.4);
        _compact.Visibility = p > 0.5 ? Visibility.Collapsed : Visibility.Visible;
        double e = Math.Clamp((p - 0.35) / 0.65, 0, 1);
        _expanded.Opacity = e * e * (3 - 2 * e); // weich ein- und ausblenden
        _expandedScale.ScaleX = _expandedScale.ScaleY = 0.94 + 0.06 * e;
        _expanded.Visibility = p < 0.05 && !_expandedWanted ? Visibility.Collapsed : Visibility.Visible;
    }
}
