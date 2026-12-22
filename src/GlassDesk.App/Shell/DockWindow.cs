using System.IO;
using System.Runtime.InteropServices;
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
using GlassDesk.Design.Controls;
using GlassDesk.Design.Theming;
using GlassDesk.Interop;

namespace GlassDesk.App.Shell;

internal enum DockItemKind { Start, App, Separator, Minimized, Trash }

internal sealed class DockItemView : Grid
{
    public DockItemKind Kind { get; }
    public DockApp? App { get; }
    public TrackedWindow? Window { get; }
    public string Label { get; }
    public readonly Image Image = new() { Stretch = Stretch.Uniform };
    public readonly Ellipse Dot = new() { Width = 4, Height = 4, Fill = Brushes.White, Visibility = Visibility.Hidden, IsHitTestVisible = false };
    public readonly TranslateTransform Bounce = new();
    public double Size { get; set; }
    public double X { get; set; }
    private Border? _fallback;

    public DockItemView(DockItemKind kind, DockApp? app, TrackedWindow? window, string label)
    {
        Kind = kind; App = app; Window = window; Label = label;
        Background = Brushes.Transparent;
        RenderTransform = Bounce;
        RenderOptions.SetBitmapScalingMode(Image, BitmapScalingMode.HighQuality);
        Children.Add(Image);
    }

    public void ShowFallback(string glyph)
    {
        if (_fallback is not null) return;
        _fallback = new Border
        {
            CornerRadius = new CornerRadius(12), Margin = new Thickness(4),
            Background = new LinearGradientBrush(Color.FromRgb(0x6A, 0xB8, 0xFF), Color.FromRgb(0x1E, 0x5E, 0xE8), 90),
            Child = new Viewbox { Margin = new Thickness(9), Child = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe Fluent Icons"), Foreground = Brushes.White } },
        };
        Children.Insert(0, _fallback);
    }
}

/// <summary>
/// Das Dock arbeitet wie die Windows-Taskleiste: Start-Taste, in Windows angeheftete Apps,
/// laufende Programme, Fenster-Vorschau beim Überfahren – im macOS-Design mit Vergrößerung.
/// </summary>
public sealed class DockWindow : ShellWindow
{
    /// <summary>Datenformat, mit dem Explore 26 Programme ins Dock zieht.</summary>
    public const string AppDragFormat = "GlassDesk.Apps";

    private const double Gap = 4, Pad = 6, BottomMargin = 6, LabelSpace = 44;
    /// <summary>Obergrenze der Vergrößerung: ein Symbol wird höchstens 1,5-mal so groß.</summary>
    public const double MaxMagnification = 1.5;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHQueryRecycleBin(string? root, ref SHQUERYRBINFO info);
    [StructLayout(LayoutKind.Sequential, Pack = 4)] private struct SHQUERYRBINFO { public int cbSize; public long i64Size; public long i64NumItems; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHEmptyRecycleBin(nint hwnd, string? root, uint flags);

    private readonly ShellHost _host;
    private readonly Canvas _canvas = new();
    private readonly Border _pill = new();
    private readonly ImageBrush _pillBackdrop = new() { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.RelativeToBoundingBox };
    private readonly Rectangle _pillGlass = new() { IsHitTestVisible = false };
    private LiquidGlassEffect? _liquid;
    private readonly Border _hitZone = new() { Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)) };
    private readonly Border _label = new();
    private readonly TextBlock _labelText = new() { Foreground = Brushes.White, FontSize = 13 };
    private readonly List<DockItemView> _items = new();
    private readonly List<string> _runningOrder = new();
    private readonly DispatcherTimer _previewTimer = new() { Interval = TimeSpan.FromMilliseconds(320) };
    private readonly DispatcherTimer _previewHide = new() { Interval = TimeSpan.FromMilliseconds(260) };
    private AppBar? _appBar;
    private WindowPreview? _preview;
    private DockItemView? _previewItem, _hovered;
    private string _signature = "";

    private double _hover, _hoverTarget, _mouseX = double.NaN;
    private bool _animating, _inside, _trashFull;
    private DockItemView? _pressItem, _dragItem;
    private Point _pressPos;
    private TimeSpan _lastFrame;

    private static DockSettings S => App.Settings.Dock;
    private double IconSize => S.IconSize;
    private double MagSize => S.Magnification ? Math.Clamp(S.MagnifiedSize, IconSize, IconSize * MaxMagnification) : IconSize;
    private double PillHeight => IconSize + 2 * Pad;
    public double ReservedHeight => PillHeight + BottomMargin + 4;
    private double WindowHeightDip => BottomMargin + PillHeight + (MagSize - IconSize) + LabelSpace;

    public DockWindow(ShellHost host, MonitorInfo monitor) : base(monitor)
    {
        _host = host;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        NoActivate = true;
        Title = Loc.T("GlassDesk Dock");
        FontFamily = (FontFamily)FindResource("SystemFont");

        _pill.CornerRadius = new CornerRadius(Math.Round(IconSize * 0.42 + Pad));
        _pillGlass.Fill = _pillBackdrop;
        _pillGlass.RadiusX = _pillGlass.RadiusY = _pill.CornerRadius.TopLeft;
        var tint = new Border { CornerRadius = _pill.CornerRadius, BorderThickness = new Thickness(1) };
        tint.SetResourceReference(Border.BackgroundProperty, "GlassTintBrush");
        tint.SetResourceReference(Border.BorderBrushProperty, "GlassHighlightBrush");
        var rim = new Border { CornerRadius = _pill.CornerRadius, BorderThickness = new Thickness(1), Margin = new Thickness(1), IsHitTestVisible = false };
        rim.SetResourceReference(Border.BorderBrushProperty, "GlassInnerRimBrush");
        _pill.Child = new Grid { Children = { _pillGlass, tint, rim } };
        _pill.Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 4, Direction = 270, Opacity = 0.28, RenderingBias = RenderingBias.Performance };

        _label.Background = new SolidColorBrush(Color.FromArgb(0xD9, 0x2A, 0x2A, 0x30));
        _label.BorderBrush = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF));
        _label.BorderThickness = new Thickness(1);
        _label.CornerRadius = new CornerRadius(7);
        _label.Padding = new Thickness(10, 4, 10, 5);
        _label.Child = _labelText;
        _label.Visibility = Visibility.Hidden;
        _label.IsHitTestVisible = false;

        _canvas.Children.Add(_hitZone);
        _canvas.Children.Add(_pill);
        _canvas.Children.Add(_label);
        Content = _canvas;

        MouseEnter += (_, _) => RefreshTrashState();
        MouseMove += (_, e) => DragMove(e);
        PreviewMouseLeftButtonUp += (_, e) => { _pressItem = null; if (_dragItem is not null) { EndDrag(); e.Handled = true; } };
        LostMouseCapture += (_, _) => { if (_dragItem is not null) EndDrag(); };
        MouseMove += (_, e) => { _mouseX = e.GetPosition(_canvas).X; _inside = true; _hoverTarget = 1; if (!S.Magnification) _hover = 1; StartAnimation(); Layout(); };
        MouseLeave += (_, _) => { _inside = false; _hoverTarget = 0; StartAnimation(); Layout(); };
        _previewTimer.Tick += (_, _) => { _previewTimer.Stop(); OpenPreview(); };
        _previewHide.Tick += (_, _) => { _previewHide.Stop(); ClosePreview(); };

        // Apps, Verknüpfungen, Programme und Ordner ins Dock ziehen = anheften
        AllowDrop = true;
        // Dokumente auf ein Programm ziehen = damit öffnen
        DragOver += (_, e) => { e.Effects = OpensWith(e) is not null ? DragDropEffects.Copy : DropPaths(e.Data).Count > 0 ? DragDropEffects.Link : DragDropEffects.None; e.Handled = true; };
        Drop += (_, e) =>
        {
            var paths = DropPaths(e.Data);
            if (paths.Count == 0) return;
            e.Handled = true;
            if (OpensWith(e) is { } app) { e.Effects = DragDropEffects.Copy; ShellActions.OpenFilesWith(app, paths); return; }
            e.Effects = DragDropEffects.Link;
            PinToDock(paths);
        };

        _host.Tracker.WindowsChanged += Rebuild;
        Finder.FinderWindow.WindowsChanged += Rebuild;
        Windows.CalendarWindow.StateChanged += Rebuild;
        WallpaperService.Changed += UpdateBackdrop;
        ThemeManager.Changed += OnThemeChanged;
        Closed += (_, _) =>
        {
            _host.Tracker.WindowsChanged -= Rebuild;
            Finder.FinderWindow.WindowsChanged -= Rebuild;
            Windows.CalendarWindow.StateChanged -= Rebuild;
            WallpaperService.Changed -= UpdateBackdrop;
            ThemeManager.Changed -= OnThemeChanged;
            StopAnimation();
            ClosePreview();
            _appBar?.Dispose();
        };
        Loaded += (_, _) => { Rebuild(); UpdateBackdrop(); };
    }

    private void OnThemeChanged(object? sender, EventArgs e) => UpdateBackdrop();

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _appBar = new AppBar(Handle, AppBarEdge.Bottom);
        Reserve();
    }

    public void Reserve()
    {
        double s = Monitor.DpiScale;
        _appBar?.Reserve(Monitor.Bounds, (int)Math.Round(ReservedHeight * s));
        int h = (int)Math.Round(WindowHeightDip * s);
        Place(new Native.RECT { Left = Monitor.Bounds.Left, Right = Monitor.Bounds.Right, Bottom = Monitor.Bounds.Bottom, Top = Monitor.Bounds.Bottom - h }, Win.HWND_TOPMOST);
        Layout();
    }

    protected override nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (_appBar is not null && msg == _appBar.CallbackMessage)
        {
            if ((int)wParam == AppBar.ABN_POSCHANGED) Reserve();
            handled = true; // Vollbild erkennt der ShellHost selbst – pro Monitor und zuverlässig
        }
        return 0;
    }

    // ---------------- Inhalt ----------------

    private List<DockApp> PinnedApps()
    {
        S.Pinned ??= AppCatalog.DefaultPinned();
        var result = new List<DockApp> { Mark(AppCatalog.Resolve(AppCatalog.Finder), false) };
        foreach (var pin in AppCatalog.WindowsPins().Where(p => !S.HiddenWindowsPins.Contains(p, StringComparer.OrdinalIgnoreCase)))
            result.Add(Mark(AppCatalog.Resolve(pin), true));
        foreach (var entry in S.Pinned)
        {
            var app = AppCatalog.Resolve(entry);
            bool duplicate = result.Any(r => r.Id.Equals(app.Id, StringComparison.OrdinalIgnoreCase)
                || (app.ExePath is not null && string.Equals(r.ExePath, app.ExePath, StringComparison.OrdinalIgnoreCase)));
            if (!duplicate) result.Add(Mark(app, false));
        }
        if (Windows.CalendarWindow.Current is not null && !result.Any(r => r.Id == AppCatalog.Calendar))
            result.Add(AppCatalog.Resolve(AppCatalog.Calendar));
        return result;
    }

    private static DockApp Mark(DockApp a, bool windowsPin) { a.IsPinned = true; a.IsWindowsPin = windowsPin; return a; }

    public void Rebuild() => Rebuild(force: false);

    public void Rebuild(bool force)
    {
        var windows = _host.Tracker.Windows;
        var apps = PinnedApps();

        // Explorer-Fenster (z. B. Papierkorb) gehören zu Explore 26 und bekommen kein zweites Symbol
        // Fenster einer angehefteten App bekommen kein zweites Symbol (z. B. Chrome)
        var covered = apps.SelectMany(TargetsOf).Select(t => t.Hwnd).ToHashSet();
        var open = windows.Where(w => !covered.Contains(w.Hwnd)).ToList();
        var runningExes = open.Where(w => w.AppId is null && w.ExePath is not null && !AppCatalog.IsExplorer(w.ExePath)).Select(w => w.ExePath!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var runningIds = open.Where(w => w.AppId is not null).GroupBy(w => w.AppId!, StringComparer.OrdinalIgnoreCase).ToList();
        _runningOrder.RemoveAll(e => !runningExes.Contains(e, StringComparer.OrdinalIgnoreCase));
        foreach (var exe in runningExes.Where(e => !_runningOrder.Contains(e, StringComparer.OrdinalIgnoreCase))) _runningOrder.Add(exe);
        foreach (var exe in _runningOrder)
            if (!apps.Any(a => string.Equals(a.ExePath, exe, StringComparison.OrdinalIgnoreCase))) apps.Add(AppCatalog.FromRunning(exe));
        foreach (var g in runningIds)
            if (!apps.Any(a => string.Equals(a.AppId, g.Key, StringComparison.OrdinalIgnoreCase))) apps.Add(AppCatalog.FromAppId(g.Key, g.First().Title));

        ApplyOrder(apps);

        var minimized = windows.Where(w => w.IsMinimized).Take(6).ToList();
        var signature = string.Join("|", apps.Select(a => a.Id)) + "#" + string.Join(",", minimized.Select(m => m.Hwnd));
        if (!force && signature == _signature && _items.Count > 0) { UpdateDots(); return; }
        _signature = signature;

        // Wichtig: auch die Punkte entfernen – sonst sammeln sie sich unter dem Dock an
        foreach (var item in _items) { _canvas.Children.Remove(item); _canvas.Children.Remove(item.Dot); }
        _items.Clear();

        var start = new DockItemView(DockItemKind.Start, null, null, "Start");
        _ = IconService.GetStartIcon().ContinueWith(t => Dispatcher.BeginInvoke(() => start.Image.Source = t.Result), TaskScheduler.Default);
        AddItem(start);
        foreach (var app in apps)
        {
            var view = new DockItemView(DockItemKind.App, app, null, app.Name);
            LoadIcon(view, app);
            AddItem(view);
        }
        AddItem(new DockItemView(DockItemKind.Separator, null, null, string.Empty));
        foreach (var w in minimized)
        {
            var app = w.AppId is not null ? AppCatalog.FromAppId(w.AppId, w.Title) : w.ExePath is null ? null : AppCatalog.FromRunning(w.ExePath);
            var view = new DockItemView(DockItemKind.Minimized, app, w, w.Title);
            if (app is not null) LoadIcon(view, app);
            AddItem(view);
        }
        var trash = new DockItemView(DockItemKind.Trash, null, null, "Papierkorb");
        AddItem(trash);
        RefreshTrashState();
        UpdateDots();
        Layout();
    }

    private IEnumerable<PreviewTarget> TargetsOf(DockApp app)
    {
        if (app.Id == AppCatalog.Finder)
            return Finder.FinderWindow.All.Select(f => new PreviewTarget(f.Handle, f.Title))
                .Concat(_host.Tracker.WindowsOf(AppCatalog.ExplorerPath).Select(w => new PreviewTarget(w.Hwnd, w.Title)));
        if (app.Id == AppCatalog.Calendar)
            return Windows.CalendarWindow.Current is { } calendar ? [new PreviewTarget(calendar.Handle, calendar.Title)] : [];
        return _host.Tracker.WindowsOf(app).Select(w => new PreviewTarget(w.Hwnd, w.Title));
    }

    private void UpdateDots()
    {
        foreach (var v in _items.Where(i => i.Kind == DockItemKind.App && i.App is not null))
            v.Dot.Visibility = S.ShowRunningIndicators && TargetsOf(v.App!).Any() ? Visibility.Visible : Visibility.Hidden;
    }

    private void AddItem(DockItemView view)
    {
        _items.Add(view);
        _canvas.Children.Add(view);
        _canvas.Children.Add(view.Dot);
        view.MouseLeftButtonUp += Item_Click;
        if (view.Kind == DockItemKind.App && view.App?.Id != AppCatalog.Finder)
            view.PreviewMouseLeftButtonDown += (_, e) => { _pressItem = view; _pressPos = e.GetPosition(_canvas); };
        view.MouseRightButtonUp += Item_RightClick;
        if (view.Kind == DockItemKind.Separator)
            view.Children.Add(new Border { Width = 1, Margin = new Thickness(0, 8, 0, 8), Background = new SolidColorBrush(Color.FromArgb(0x4D, 0xFF, 0xFF, 0xFF)) });
    }

    // ---------------- Umsortieren per Ziehen ----------------

    /// <summary>Sortiert nach der gespeicherten Reihenfolge; Explore 26 bleibt vorne, neue Apps kommen ans Ende.</summary>
    private static void ApplyOrder(List<DockApp> apps)
    {
        if (S.Order.Count == 0 || apps.Count < 2) return;
        int Rank(DockApp a) { int i = S.Order.FindIndex(o => o.Equals(a.Id, StringComparison.OrdinalIgnoreCase)); return i < 0 ? int.MaxValue : i; }
        var sorted = apps.Skip(1).Select((a, i) => (a, i)).OrderBy(t => Rank(t.a)).ThenBy(t => t.i).Select(t => t.a).ToList();
        apps.RemoveRange(1, apps.Count - 1);
        apps.AddRange(sorted);
    }

    private List<DockItemView> MovableItems() =>
        _items.Where(i => i.Kind == DockItemKind.App && i.App is not null && i.App.Id != AppCatalog.Finder).ToList();

    private void DragMove(MouseEventArgs e)
    {
        if (_pressItem is null || e.LeftButton != MouseButtonState.Pressed) return;
        var p = e.GetPosition(_canvas);
        if (_dragItem is null)
        {
            if (Math.Abs(p.X - _pressPos.X) < 8) return;
            _dragItem = _pressItem;
            _dragItem.Opacity = 0.55;
            ClosePreview();
            CaptureMouse();
        }
        var movable = MovableItems();
        var others = movable.Where(i => !ReferenceEquals(i, _dragItem)).ToList();
        int k = others.Count(o => o.X + o.Size / 2 < p.X);
        others.Insert(k, _dragItem);
        if (others.SequenceEqual(movable)) return;
        // Die verschiebbaren Symbole liegen im Dock direkt hintereinander
        int start = _items.IndexOf(movable[0]);
        for (int i = 0; i < others.Count; i++) _items[start + i] = others[i];
        Layout();
    }

    private void EndDrag()
    {
        var item = _dragItem;
        _dragItem = null;
        _pressItem = null;
        if (item is null) return;
        item.Opacity = 1;
        if (IsMouseCaptured) ReleaseMouseCapture();
        S.Order = MovableItems().Select(i => i.App!.Id).ToList();
        _signature = "";
        App.SaveSettings();
        Rebuild();
    }

    private void LoadIcon(DockItemView view, DockApp app) =>
        _ = IconService.GetAppIcon(app).ContinueWith(t => Dispatcher.BeginInvoke(() =>
        {
            if (t.Status == TaskStatus.RanToCompletion && t.Result is { } img) view.Image.Source = img;
            else view.ShowFallback(app.Glyph ?? "");
        }), TaskScheduler.Default);

    private void RefreshTrashState()
    {
        var info = new SHQUERYRBINFO { cbSize = Marshal.SizeOf<SHQUERYRBINFO>() };
        _trashFull = SHQueryRecycleBin(null, ref info) == 0 && info.i64NumItems > 0;
        if (_items.LastOrDefault(i => i.Kind == DockItemKind.Trash) is not { } trash) return;
        _ = IconService.GetTrashIcon(_trashFull).ContinueWith(t => Dispatcher.BeginInvoke(() => trash.Image.Source = t.Result), TaskScheduler.Default);
    }

    // ---------------- Layout & Vergrößerung ----------------

    private double BaseWidth(DockItemView v) => v.Kind == DockItemKind.Separator ? 13 : IconSize;

    private void Layout()
    {
        if (ActualWidth <= 0 || _items.Count == 0) return;
        double W = ActualWidth, H = WindowHeightDip, s = IconSize, m = MagSize;
        double baseline = H - BottomMargin - Pad;

        double baseTotal = _items.Sum(BaseWidth) + Gap * (_items.Count - 1);
        double bx = (W - baseTotal) / 2;
        var centers = new double[_items.Count];
        for (int i = 0; i < _items.Count; i++) { double w = BaseWidth(_items[i]); centers[i] = bx + w / 2; bx += w + Gap; }

        double range = s * 2.8;
        for (int i = 0; i < _items.Count; i++)
        {
            var v = _items[i];
            if (v.Kind == DockItemKind.Separator || double.IsNaN(_mouseX) || _hover <= 0) { v.Size = BaseWidth(v); continue; }
            double d = Math.Abs(_mouseX - centers[i]);
            double f = d < range ? (Math.Cos(Math.PI * d / range) + 1) / 2 : 0;
            v.Size = s + (m - s) * f * _hover;
        }

        double total = _items.Sum(v => v.Size) + Gap * (_items.Count - 1);
        double x = (W - total) / 2;
        DockItemView? hovered = null;
        foreach (var v in _items)
        {
            v.X = x;
            bool sep = v.Kind == DockItemKind.Separator;
            double h = sep ? s : v.Size;
            v.Width = v.Size;
            v.Height = h;
            Canvas.SetLeft(v, x);
            Canvas.SetTop(v, baseline - h);
            Canvas.SetLeft(v.Dot, x + v.Size / 2 - 2);
            Canvas.SetTop(v.Dot, baseline + 1);
            if (!sep && _inside && _mouseX >= x - Gap / 2 && _mouseX <= x + v.Size + Gap / 2) hovered = v;
            x += v.Size + Gap;
        }

        double iconsX = (W - total) / 2 - Pad, iconsW = total + 2 * Pad, pillY = H - BottomMargin - PillHeight;
        // Lange Leiste: Glas über die ganze Breite, die Symbole bleiben mittig
        double side = 10;
        bool longBar = S.LongBar && W - 2 * side > iconsW;
        double pillX = longBar ? side : iconsX, pillW = longBar ? W - 2 * side : iconsW;
        Canvas.SetLeft(_pill, pillX);
        Canvas.SetTop(_pill, pillY);
        _pill.Width = pillW;
        _pill.Height = PillHeight;
        _liquid?.Fit(pillW, PillHeight, _pill.CornerRadius.TopLeft);

        double zoneH = (m - s) * _hover + 4;
        Canvas.SetLeft(_hitZone, iconsX);
        Canvas.SetTop(_hitZone, pillY - zoneH);
        _hitZone.Width = iconsW;
        _hitZone.Height = zoneH;

        UpdateHovered(hovered, baseline);
        UpdateBackdropViewbox(pillX, pillY, pillW, PillHeight);
    }

    private void UpdateHovered(DockItemView? hovered, double baseline)
    {
        if (!ReferenceEquals(hovered, _hovered))
        {
            _hovered = hovered;
            _previewTimer.Stop();
            if (hovered?.Kind == DockItemKind.App && hovered.App is not null && App.Settings.Features.WindowPreviews && TargetsOf(hovered.App).Any())
            {
                _previewHide.Stop();
                _previewTimer.Start();
            }
            else if (_preview is not null) _previewHide.Start();
        }
        bool showLabel = hovered is not null && _hover >= 0.3 && _preview is null;
        _label.Visibility = showLabel ? Visibility.Visible : Visibility.Hidden;
        if (!showLabel) return;
        _labelText.Text = Loc.T(hovered!.Label.Length > 50 ? hovered.Label[..47] + "…" : hovered.Label);
        _label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(_label, hovered.X + hovered.Size / 2 - _label.DesiredSize.Width / 2);
        Canvas.SetTop(_label, baseline - hovered.Size - _label.DesiredSize.Height - 8);
    }

    // ---------------- Fenster-Vorschau ----------------

    private void OpenPreview()
    {
        if (_hovered?.App is not { } app) return;
        var targets = TargetsOf(app).ToList();
        if (targets.Count == 0) return;
        ClosePreview();
        var origin = PointToScreen(new Point(_hovered.X + _hovered.Size / 2, 0));
        double s = Monitor.DpiScale;
        var bottom = (Monitor.Bounds.Bottom / s) - ReservedHeight - (MagSize - IconSize) - 6;
        _previewItem = _hovered;
        _preview = new WindowPreview(targets, origin.X / s, bottom, Monitor);
        _preview.MouseEnter += (_, _) => _previewHide.Stop();
        _preview.MouseLeave += (_, _) => _previewHide.Start();
        _preview.Closed += (_, _) => { _preview = null; _previewItem = null; };
        _preview.Show();
    }

    private void ClosePreview() { _previewTimer.Stop(); _previewHide.Stop(); _preview?.Close(); _preview = null; }

    // ---------------- Hintergrund & Animation ----------------

    private void UpdateBackdrop()
    {
        _pillBackdrop.ImageSource = WallpaperService.Get(Monitor.Width, Monitor.Height).Glass;
        _liquid = LiquidGlassEffect.TryCreate();
        _pillGlass.Effect = _liquid;
        Layout();
    }

    private void UpdateBackdropViewbox(double x, double y, double w, double h)
    {
        double s = Monitor.DpiScale;
        double winTopPx = Monitor.Bounds.Bottom - Math.Round(WindowHeightDip * s);
        _pillBackdrop.Viewbox = new Rect(x * s / Monitor.Width, (winTopPx - Monitor.Bounds.Top + y * s) / Monitor.Height, w * s / Monitor.Width, h * s / Monitor.Height);
    }

    private void StartAnimation()
    {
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
        double dt = _lastFrame == TimeSpan.Zero ? 1 / 60.0 : Math.Clamp((t - _lastFrame).TotalSeconds, 0, 0.05);
        _lastFrame = t;
        if (!Motion.Enabled) _hover = _hoverTarget;
        else _hover += (_hoverTarget - _hover) * Math.Min(1, dt * 14);
        if (Math.Abs(_hoverTarget - _hover) < 0.002) { _hover = _hoverTarget; StopAnimation(); }
        Layout();
    }

    // ---------------- Klicks ----------------

    private void Item_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is not DockItemView v) return;
        e.Handled = true;
        ClosePreview();
        switch (v.Kind)
        {
            case DockItemKind.Start: ShellActions.OpenStartMenu(); break;
            case DockItemKind.Trash: ShellActions.OpenRecycleBin(); break;
            case DockItemKind.Minimized when v.Window is not null: Win.Activate(v.Window.Hwnd); break;
            case DockItemKind.App when v.App is not null: ActivateOrLaunch(v); break;
        }
    }

    /// <summary>Wie in der Windows-Taskleiste: starten, nach vorne holen oder wieder minimieren.</summary>
    private void ActivateOrLaunch(DockItemView v)
    {
        var app = v.App!;
        var targets = TargetsOf(app).ToList();
        if (targets.Count == 0)
        {
            if (ShellActions.Launch(app.Launch)) StartBounce(v);
            return;
        }
        var fg = Win.GetForegroundWindow();
        int idx = targets.FindIndex(t => t.Hwnd == fg);
        if (targets.Count == 1 && idx == 0) { Win.Minimize(fg); return; }
        // Von einem anderen Programm zurück: das zuletzt benutzte Fenster, nicht das älteste
        if (idx < 0 && app.Id == AppCatalog.Finder && Finder.FinderWindow.MostRecent is not null) { Finder.FinderWindow.Return(); return; }
        Win.Activate(targets[idx >= 0 ? (idx + 1) % targets.Count : 0].Hwnd);
    }

    private void StartBounce(DockItemView v)
    {
        if (!Motion.Enabled) return;
        var anim = new DoubleAnimationUsingKeyFrames { RepeatBehavior = new RepeatBehavior(2) };
        anim.KeyFrames.Add(new EasingDoubleKeyFrame(-IconSize * 0.4, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(280)), new QuadraticEase { EasingMode = EasingMode.EaseOut }));
        anim.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(560)), new BounceEase { Bounces = 1, Bounciness = 4, EasingMode = EasingMode.EaseOut }));
        v.Bounce.BeginAnimation(TranslateTransform.YProperty, anim);
    }

    private void Item_RightClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not DockItemView v || v.Kind is DockItemKind.Separator or DockItemKind.Start) return;
        e.Handled = true;
        ClosePreview();
        var menu = new ContextMenu { Placement = System.Windows.Controls.Primitives.PlacementMode.Top, PlacementTarget = v };
        MenuItem Item(string header, Action action, bool enabled = true)
        {
            var mi = new MenuItem { Header = header, IsEnabled = enabled };
            mi.Click += (_, _) => action();
            return mi;
        }

        if (v.Kind == DockItemKind.Trash)
        {
            menu.Items.Add(Item("Öffnen", ShellActions.OpenRecycleBin));
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("Papierkorb entleeren …", () => { SHEmptyRecycleBin(Handle, null, 0); RefreshTrashState(); }, _trashFull));
        }
        else if (v.Kind == DockItemKind.Minimized && v.Window is not null)
        {
            var hwnd = v.Window.Hwnd;
            menu.Items.Add(Item("Wiederherstellen", () => Win.Activate(hwnd)));
            menu.Items.Add(Item("Schließen", () => Win.RequestClose(hwnd)));
            menu.Items.Add(Item("Task beenden", () => ForceQuit([hwnd])));
        }
        else if (v.App is not null)
        {
            var app = v.App;
            var targets = TargetsOf(app).ToList();
            foreach (var t in targets.Take(12))
            {
                var h = t.Hwnd;
                menu.Items.Add(Item(t.Title.Length > 50 ? t.Title[..47] + "…" : t.Title, () => Win.Activate(h)));
            }
            if (targets.Count > 0) menu.Items.Add(new Separator());
            menu.Items.Add(Item(targets.Count > 0 ? "Neues Fenster" : "Öffnen", () => { if (ShellActions.Launch(app.Launch)) StartBounce(v); }));
            if (app.Id == AppCatalog.Finder)
                menu.Items.Add(FileManagerSwitch.UsesExplore26
                    ? Item("Zum Windows Explorer wechseln", () => FileManagerSwitch.ToWindowsExplorer(Finder.FinderWindow.All.LastOrDefault()))
                    : Item("Zu Explore 26 wechseln", () => FileManagerSwitch.ToExplore26()));
            if (app.Id != AppCatalog.Finder)
            {
                var keep = new MenuItem { Header = "Im Dock behalten", IsCheckable = true, IsChecked = app.IsPinned };
                keep.Click += (_, _) => TogglePin(app);
                menu.Items.Add(keep);
            }
            if (app.ExePath is not null && File.Exists(app.ExePath))
                menu.Items.Add(Item("In Explore 26 zeigen", () => ShellActions.RevealInFinder(app.ExePath)));
            if (targets.Count > 0)
            {
                menu.Items.Add(new Separator());
                menu.Items.Add(Item(targets.Count > 1 ? "Alle Fenster schließen" : "Beenden", () => { foreach (var t in targets) Win.RequestClose(t.Hwnd); }));
                menu.Items.Add(Item("Task beenden", () => ForceQuit(targets.Select(t => t.Hwnd))));
            }
        }
        // Immer da: neue App ins Dock holen
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("App zum Dock hinzufügen …", () => AppPickerWindow.ShowPicker(forDock: true)));
        menu.IsOpen = true;
    }

    /// <summary>Eine App (Pfad, Verknüpfung oder shell:AppsFolder\…) dauerhaft ins Dock legen.</summary>
    public static void PinToDock(IEnumerable<string> targets)
    {
        var s = App.Settings.Dock;
        s.Pinned ??= AppCatalog.DefaultPinned();
        int added = 0;
        foreach (var p in targets.Where(t => !string.IsNullOrWhiteSpace(t)))
        {
            s.HiddenWindowsPins.RemoveAll(h => h.Equals(p, StringComparison.OrdinalIgnoreCase));
            if (!s.Pinned.Contains(p, StringComparer.OrdinalIgnoreCase)) { s.Pinned.Add(p); added++; }
        }
        App.SaveSettings();
        ShellHost.Current?.RefreshDock();
        Log.Info($"Ins Dock gelegt: {added} Eintrag/Einträge");
    }

    private static readonly string[] Protected = ["explorer", "csrss", "winlogon", "dwm", "lsass", "services", "smss", "wininit", "svchost", "sihost", "ctfmon"];

    /// <summary>
    /// Wie "Task beenden" im Task-Manager: Programm sofort beenden, auch wenn es nicht mehr reagiert.
    /// Windows-Systemprozesse und GlassDesk selbst sind ausgenommen.
    /// </summary>
    private static void ForceQuit(IEnumerable<nint> windows)
    {
        foreach (var pid in windows.Select(Win.GetProcessId).Where(p => p != 0 && p != (uint)Environment.ProcessId).Distinct())
        {
            try
            {
                using var proc = System.Diagnostics.Process.GetProcessById((int)pid);
                if (Protected.Contains(proc.ProcessName, StringComparer.OrdinalIgnoreCase)) continue;
                Log.Info($"Task beenden: {proc.ProcessName}");
                proc.Kill(entireProcessTree: false);
            }
            catch (Exception ex) { Log.Warn("Task konnte nicht beendet werden", ex); }
        }
    }

    /// <summary>Das Programm unter der Maus, wenn nur Dokumente gezogen werden. Programme und Ordner werden weiterhin angeheftet.</summary>
    private static string? OpensWith(DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] { Length: > 0 } files || files.Any(f => !File.Exists(f) || ShellActions.IsProgram(f))) return null;
        for (var d = e.OriginalSource as DependencyObject; d is Visual; d = VisualTreeHelper.GetParent(d))
            if (d is DockItemView { App: { } app })
                return ShellActions.IsProgram(app.Launch) ? app.Launch : ShellActions.IsProgram(app.ExePath) ? app.ExePath : null;
        return null;
    }

    private static List<string> DropPaths(IDataObject data)
    {
        if (data.GetDataPresent(AppDragFormat) && data.GetData(AppDragFormat) is string apps)
            return apps.Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] files)
        {
            var real = files.Where(f => File.Exists(f) || Directory.Exists(f)).ToList();
            if (real.Count > 0) return real;
        }
        // Aus dem Startmenü gezogene Apps kommen nicht als Datei, sondern als Shell-Objekt
        return ShellDrop.Targets(data);
    }

    private void TogglePin(DockApp app)
    {
        S.Pinned ??= AppCatalog.DefaultPinned();
        if (app.IsWindowsPin) S.HiddenWindowsPins.Add(app.Id);
        else if (app.IsPinned) S.Pinned.RemoveAll(p => p.Equals(app.Id, StringComparison.OrdinalIgnoreCase));
        else
        {
            S.HiddenWindowsPins.RemoveAll(p => p.Equals(app.Id, StringComparison.OrdinalIgnoreCase));
            if (!S.Pinned.Contains(app.Id, StringComparer.OrdinalIgnoreCase)) S.Pinned.Add(app.Id);
        }
        App.SaveSettings();
        Rebuild(force: true);
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        Layout();
    }
}
