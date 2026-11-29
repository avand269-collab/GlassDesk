using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using GlassDesk.App.Services;
using GlassDesk.Core;
using GlassDesk.Design.Theming;
using GlassDesk.Interop;

namespace GlassDesk.App.Shell;

public sealed class SpotlightHeader { public required string Text { get; init; } }

/// <summary>Eine Ergebniszeile; das Symbol wird im Hintergrund nachgeladen.</summary>
public sealed class SpotlightRow : INotifyPropertyChanged
{
    private ImageSource? _icon;
    public required SearchResult Result { get; init; }
    public string? Glyph => _icon is null ? Result.Glyph ?? "" : null;
    public string Hint { get; set; } = string.Empty;
    public ImageSource? Icon { get => _icon; set { _icon = value; Raise(); Raise(nameof(Glyph)); } }
    public event PropertyChangedEventHandler? PropertyChanged;
    private void Raise([CallerMemberName] string? p = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(p));
}

/// <summary>Spotlight: mittig auf dem Bildschirm, sofortige Ergebnisse, Eingabe startet.</summary>
public partial class SpotlightWindow : Window
{
    private static SpotlightWindow? _open;
    public static bool IsOpen => _open is not null;
    public static event Action<bool>? OpenChanged;
    private static DateTime _closedAt;

    private readonly MonitorInfo _monitor;
    private readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(110) };
    private readonly DispatcherTimer _shapeTimer = new() { Interval = TimeSpan.FromMilliseconds(30) };
    private CancellationTokenSource? _cts;
    private CompositionBackdrop? _backdrop;
    private ResultKind? _filter;
    private bool _closing;
    private readonly DateTime _openedAt = DateTime.Now;
    private string _lastShapes = string.Empty;
    private const double PillClosed = 52, PillOpen = 560;
    private bool _framing;

    private SpotlightWindow(MonitorInfo monitor)
    {
        _monitor = monitor;
        InitializeComponent();
        double s = monitor.DpiScale;
        Left = (monitor.Bounds.Left + monitor.Width / 2.0) / s - Width / 2;
        Top = monitor.Bounds.Top / s + monitor.Height / s * 0.2;
        _debounce.Tick += (_, _) => { _debounce.Stop(); _ = RunSearchAsync(); };
        _shapeTimer.Tick += (_, _) => { _shapeTimer.Stop(); UpdateShapes(); };
        LayoutUpdated += (_, _) => { if (!_closing) { _shapeTimer.Stop(); _shapeTimer.Start(); } };
        Loaded += OnLoaded;
        Deactivated += (_, _) => { if ((DateTime.Now - _openedAt).TotalMilliseconds > 400) CloseAnimated(); };
        // Wurde Spotlight nie aktiv (Klick auf den Schreibtisch), meldet Windows kein "Deaktiviert" –
        // dann schließt der Wechsel des Vordergrundfensters es trotzdem.
        Action<nint, bool> onForeground = (h, _) =>
        {
            if ((DateTime.Now - _openedAt).TotalMilliseconds > 400 && h != new WindowInteropHelper(this).Handle) Dispatcher.BeginInvoke(CloseAnimated);
        };
        if (ShellHost.Current is { } shellHost) shellHost.Tracker.ForegroundChanged += onForeground;
        Closed += (_, _) => { if (ShellHost.Current is { } host) host.Tracker.ForegroundChanged -= onForeground; };
        Closed += (_, _) => { StopFraming(); _backdrop?.Dispose(); _open = null; _closedAt = DateTime.Now; OpenChanged?.Invoke(false); MemoryService.Schedule(); };
    }

    /// <summary>Öffnet Spotlight auf dem Monitor unter der Maus – oder schließt es, wenn es offen ist.</summary>
    public static void Toggle()
    {
        if (_open is { _closing: true } closing) { closing.ForceClose(); return; } // zweiter Klick beim Schließen: sofort weg
        if (_open is not null) { _open.CloseAnimated(); return; }
        Open(null);
    }

    /// <summary>Öffnet Spotlight, auf Wunsch direkt mit einem Filter (Programme, Dateien …).</summary>
    public static void Open(ResultKind? filter)
    {
        // Ein Fenster, das gerade schließt, wird sofort beendet statt "wiederbelebt"
        if (_open is { _closing: true } closing) closing.ForceClose();
        if (_open is not null) { _open.ApplyFilter(filter); return; }
        if ((DateTime.Now - _closedAt).TotalMilliseconds < 120) return;
        var cursor = System.Windows.Forms.Cursor.Position;
        var monitors = Monitors.All();
        var m = monitors.FirstOrDefault(x => cursor.X >= x.Bounds.Left && cursor.X < x.Bounds.Right && cursor.Y >= x.Bounds.Top && cursor.Y < x.Bounds.Bottom) ?? monitors[0];
        _open = new SpotlightWindow(m) { _filter = filter };
        _open.Show();
        _open.Activate();
        OpenChanged?.Invoke(true);
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_closing) return;
        var h = new WindowInteropHelper(this).Handle;
        Win.SetForegroundWindow(h);
        Query.Focus();
        Keyboard.Focus(Query);
        // Aus der Lupe aufziehen: gleiche Stelle wie auf dem Schreibtisch, die Knöpfe gleiten nur mit
        AnimatePill(PillOpen, 340, null);
        QueryArea.BeginAnimation(OpacityProperty, new DoubleAnimation(1, Motion.Enabled ? TimeSpan.FromMilliseconds(220) : TimeSpan.Zero) { BeginTime = Motion.Enabled ? TimeSpan.FromMilliseconds(110) : TimeSpan.Zero });
        MarkFilter();
        await SearchService.RefreshAppsAsync();
        if (Query.Text.Length > 0 || _filter is not null) _ = RunSearchAsync();
    }

    public void CloseAnimated()
    {
        if (_closing) return;
        _closing = true;
        ResultsPanel.Visibility = Visibility.Collapsed;
        QueryArea.BeginAnimation(OpacityProperty, new DoubleAnimation(0, Motion.Enabled ? TimeSpan.FromMilliseconds(90) : TimeSpan.Zero));
        AnimatePill(PillClosed, 240, ForceClose);
        // Sicherung: Schließen hängt nie an der Animation. Läuft sie nicht zu Ende, wird trotzdem geschlossen.
        var guard = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(450) };
        guard.Tick += (_, _) => { guard.Stop(); ForceClose(); };
        guard.Start();
    }

    private bool _closed;

    /// <summary>Schließt sofort und räumt Glasfläche und Bildtakt weg – egal in welchem Zustand das Fenster ist.</summary>
    private void ForceClose()
    {
        if (_closed) return;
        _closed = true;
        _closing = true;
        StopFraming();
        try { _backdrop?.Dispose(); } catch (Exception ex) { Log.Warn("Spotlight-Glas nicht entfernt", ex); }
        _backdrop = null;
        try { Close(); }
        catch (Exception ex)
        {
            Log.Warn("Spotlight konnte nicht normal geschlossen werden", ex);
            try { Hide(); } catch (Exception) { }
            if (ReferenceEquals(_open, this)) { _open = null; _closedAt = DateTime.Now; OpenChanged?.Invoke(false); }
        }
    }

    /// <summary>Weiche Breitenänderung; die Glasfläche folgt dabei jedem einzelnen Bild.</summary>
    private void AnimatePill(double width, int ms, Action? done)
    {
        var anim = new DoubleAnimation(width, Motion.Enabled ? TimeSpan.FromMilliseconds(ms) : TimeSpan.Zero) { EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseOut } };
        anim.Completed += (_, _) => { StopFraming(); UpdateShapes(force: true); done?.Invoke(); };
        if (!_framing) { _framing = true; CompositionTarget.Rendering += OnFrame; }
        SearchPill.BeginAnimation(WidthProperty, anim);
    }

    private void OnFrame(object? sender, EventArgs e) => UpdateShapes(force: true);

    private void StopFraming()
    {
        if (!_framing) return;
        _framing = false;
        CompositionTarget.Rendering -= OnFrame;
    }

    // ---------------- Glasflächen ----------------

    private void UpdateShapes() => UpdateShapes(force: false);

    private void UpdateShapes(bool force)
    {
        if (!IsLoaded || (_closing && !force)) return;
        var dpi = VisualTreeHelper.GetDpi(this);
        var shapes = new List<(float, float, float, float, float)>();
        foreach (var b in Tiles(Root))
        {
            var p = b.TransformToAncestor(this).Transform(new Point(0, 0));
            shapes.Add(((float)(p.X * dpi.DpiScaleX), (float)(p.Y * dpi.DpiScaleY), (float)(b.ActualWidth * dpi.DpiScaleX), (float)(b.ActualHeight * dpi.DpiScaleY), (float)(b.CornerRadius.TopLeft * dpi.DpiScaleX)));
        }
        var key = string.Join(";", shapes.Select(s => $"{s.Item1:0},{s.Item2:0},{s.Item3:0},{s.Item4:0}"));
        if (key == _lastShapes) return;
        _lastShapes = key;
        try
        {
            if (_backdrop is null)
            {
                var tl = PointToScreen(new Point(0, 0));
                var br = PointToScreen(new Point(ActualWidth, ActualHeight));
                _backdrop = new CompositionBackdrop(new Native.RECT { Left = (int)tl.X, Top = (int)tl.Y, Right = (int)Math.Ceiling(br.X), Bottom = (int)Math.Ceiling(br.Y) });
                _backdrop.Show(new WindowInteropHelper(this).Handle);
            }
            _backdrop.SetShapes(shapes);
        }
        catch (Exception ex) { Log.Warn("Spotlight-Glas nicht verfügbar", ex); }
    }

    private static IEnumerable<Border> Tiles(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is Border { Tag: "tile" } b)
            {
                if (b.IsVisible && b.ActualWidth > 0) yield return b;
                continue;
            }
            foreach (var t in Tiles(child)) yield return t;
        }
    }

    // ---------------- Suche ----------------

    private void Query_TextChanged(object sender, TextChangedEventArgs e)
    {
        bool empty = Query.Text.Length == 0;
        Placeholder.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        _debounce.Stop();
        if (empty && _filter is null) { ShowResults(null); return; }
        _debounce.Start();
    }

    private void MarkFilter()
    {
        foreach (var b in new[] { FilterApps, FilterFiles, FilterActions, FilterClipboard })
            b.IsChecked = _filter?.ToString() == (string)b.Tag;
    }

    private void ApplyFilter(ResultKind? filter)
    {
        _filter = filter;
        MarkFilter();
        Query.Focus();
        _ = RunSearchAsync();
    }

    private void Filter_Click(object sender, RoutedEventArgs e)
    {
        var button = (ToggleButton)sender;
        foreach (var b in new[] { FilterApps, FilterFiles, FilterActions, FilterClipboard }) if (b != button) b.IsChecked = false;
        _filter = button.IsChecked == true ? Enum.Parse<ResultKind>((string)button.Tag) : null;
        Query.Focus();
        _ = RunSearchAsync();
    }

    private async Task RunSearchAsync()
    {
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        var q = Query.Text.Trim();
        List<SearchResult> results;
        try
        {
            if (_filter == ResultKind.Clipboard) results = await ClipboardItemsAsync(q);
            else if (q.Length == 0 && _filter == ResultKind.App) results = SearchService.AllApps.OrderBy(a => a.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
            else if (q.Length == 0) { ShowResults(null); return; }
            else
            {
                // Programme, Aktionen und Rechner sofort – Dateien kommen nach, sobald sie da sind
                results = SearchService.QuickSearch(q, _filter);
                if (_filter is not (ResultKind.File or ResultKind.Folder)) ShowResults(results);
                var files = await SearchService.SearchFilesAsync(q, _filter, cts.Token);
                if (files.Count == 0 && _filter is not (ResultKind.File or ResultKind.Folder)) return;
                int web = results.FindIndex(r => r.Kind == ResultKind.Web);
                results.InsertRange(web < 0 ? results.Count : web, files);
            }
        }
        catch (OperationCanceledException) { return; }
        if (cts.IsCancellationRequested || _closing) return;
        ShowResults(results);
    }

    private static string Section(ResultKind k) => k switch
    {
        ResultKind.Calculator => "Rechner",
        ResultKind.App => "Programme",
        ResultKind.Action => "Aktionen",
        ResultKind.Setting => "Einstellungen",
        ResultKind.Folder => "Ordner",
        ResultKind.File => "Dokumente",
        ResultKind.Clipboard => "Zwischenablage",
        _ => "Web",
    };

    private void ShowResults(List<SearchResult>? results)
    {
        if (results is null)
        {
            ResultsPanel.Visibility = Visibility.Collapsed;
            Results.ItemsSource = null;
            return;
        }
        var order = new[] { ResultKind.Calculator, ResultKind.App, ResultKind.Action, ResultKind.Setting, ResultKind.Folder, ResultKind.File, ResultKind.Clipboard, ResultKind.Web };
        var items = new List<object>();
        bool first = true;
        // Top-Treffer ganz oben (wie macOS), danach nach Art gruppiert
        var top = results.Where(r => r.Kind is not ResultKind.Web and not ResultKind.Clipboard).MaxBy(r => r.Score);
        if (top is not null && Query.Text.Trim().Length > 0)
        {
            items.Add(new SpotlightHeader { Text = "Top-Treffer" });
            var topRow = new SpotlightRow { Result = top, Hint = "↩︎ Öffnen" };
            LoadIcon(topRow);
            items.Add(topRow);
            results = results.Where(r => r != top).ToList();
            first = false;
        }
        foreach (var group in results.GroupBy(r => r.Kind == ResultKind.Setting ? ResultKind.Action : r.Kind).OrderBy(g => Array.IndexOf(order, g.Key)))
        {
            items.Add(new SpotlightHeader { Text = Section(group.Key) });
            foreach (var r in group.OrderByDescending(r => r.Score))
            {
                var row = new SpotlightRow { Result = r, Hint = first ? "↩︎ Öffnen" : string.Empty };
                first = false;
                LoadIcon(row);
                items.Add(row);
            }
        }
        Results.ItemsSource = items;
        ResultsPanel.Visibility = Visibility.Visible;
        EmptyText.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Results.SelectedItem = items.OfType<SpotlightRow>().FirstOrDefault();
    }

    private void LoadIcon(SpotlightRow row)
    {
        var r = row.Result;
        if (r.IconPath is null) return;
        Task<ImageSource?> task = r.Kind is ResultKind.File or ResultKind.Folder
            ? IconService.GetFileIcon(r.IconPath, r.Kind == ResultKind.Folder)
            : IconService.GetIcon("spot|" + r.IconPath, r.IconPath, 64);
        _ = task.ContinueWith(t => { if (t.Status == TaskStatus.RanToCompletion && t.Result is { } img) Dispatcher.BeginInvoke(() => row.Icon = img); }, TaskScheduler.Default);
    }

    private static async Task<List<SearchResult>> ClipboardItemsAsync(string filter)
    {
        var list = new List<SearchResult>();
        try
        {
            var history = await global::Windows.ApplicationModel.DataTransfer.Clipboard.GetHistoryItemsAsync();
            if (history.Status != global::Windows.ApplicationModel.DataTransfer.ClipboardHistoryItemsResultStatus.Success)
            {
                list.Add(new SearchResult
                {
                    Kind = ResultKind.Clipboard, Title = "Zwischenablage-Verlauf ist ausgeschaltet",
                    Subtitle = "Einschalten unter Einstellungen → System → Zwischenablage (oder Win+V)", Glyph = "",
                    Run = () => ShellActions.Launch("ms-settings:clipboard"),
                });
                return list;
            }
            foreach (var item in history.Items.Take(40))
            {
                if (!item.Content.Contains(global::Windows.ApplicationModel.DataTransfer.StandardDataFormats.Text)) continue;
                var text = await item.Content.GetTextAsync();
                if (filter.Length > 0 && !text.Contains(filter, StringComparison.CurrentCultureIgnoreCase)) continue;
                var oneLine = text.ReplaceLineEndings(" ").Trim();
                var captured = item;
                list.Add(new SearchResult
                {
                    Kind = ResultKind.Clipboard,
                    Title = oneLine.Length > 90 ? oneLine[..87] + "…" : oneLine,
                    Subtitle = $"Kopiert {FinderTime(item.Timestamp.LocalDateTime)} – Eingabe legt es wieder in die Zwischenablage",
                    Glyph = "",
                    Run = () => global::Windows.ApplicationModel.DataTransfer.Clipboard.SetHistoryItemAsContent(captured),
                });
            }
        }
        catch (Exception ex)
        {
            Log.Warn("Zwischenablage-Verlauf nicht lesbar", ex);
            list.Add(new SearchResult { Kind = ResultKind.Clipboard, Title = "Zwischenablage-Verlauf nicht verfügbar", Subtitle = ex.Message, Glyph = "" });
        }
        return list;
    }

    private static string FinderTime(DateTime d) => d.Date == DateTime.Today ? $"heute {d:HH:mm}" : d.ToString("dd.MM. HH:mm");

    // ---------------- Tastatur & Ausführen ----------------

    private void Query_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var rows = (Results.ItemsSource as List<object>)?.OfType<SpotlightRow>().ToList() ?? new();
        int index = Results.SelectedItem is SpotlightRow sel ? rows.IndexOf(sel) : -1;
        switch (e.Key)
        {
            case Key.Escape:
                if (Query.Text.Length > 0) Query.Clear(); else CloseAnimated();
                e.Handled = true;
                break;
            case Key.Down when rows.Count > 0:
                Results.SelectedItem = rows[Math.Min(rows.Count - 1, index + 1)];
                Results.ScrollIntoView(Results.SelectedItem);
                e.Handled = true;
                break;
            case Key.Up when rows.Count > 0:
                Results.SelectedItem = rows[Math.Max(0, index - 1)];
                Results.ScrollIntoView(Results.SelectedItem);
                e.Handled = true;
                break;
            case Key.Enter when Results.SelectedItem is SpotlightRow row:
                Execute(row.Result, reveal: Keyboard.Modifiers.HasFlag(ModifierKeys.Control));
                e.Handled = true;
                break;
        }
    }

    private void Results_Click(object sender, MouseButtonEventArgs e)
    {
        if (Results.SelectedItem is SpotlightRow row) Execute(row.Result, reveal: false);
    }

    private void Results_DoubleClick(object sender, MouseButtonEventArgs e) { }

    private void Execute(SearchResult r, bool reveal)
    {
        SearchService.Remember(r);
        CloseAnimated();
        try
        {
            if (reveal && r.Kind is ResultKind.File or ResultKind.Folder) { ShellActions.RevealInFinder(r.Target); return; }
            if (r.Run is not null) { r.Run(); return; }
            if (r.Kind is ResultKind.File or ResultKind.Folder) { ShellActions.OpenFile(r.Target); return; }
            ShellActions.Launch(r.Target);
        }
        catch (Exception ex) { Log.Error($"Spotlight: {r.Title} konnte nicht geöffnet werden", ex); }
    }
}
