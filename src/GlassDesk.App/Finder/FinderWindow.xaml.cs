using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using GlassDesk.App.Services;
using GlassDesk.Core;
using GlassDesk.Design.Controls;
using GlassDesk.Interop;

namespace GlassDesk.App.Finder;

/// <summary>
/// Der eine Dateimanager: Aufbau, Seitenleiste, Pfade und Tabs wie der Windows-Explorer,
/// Aussehen wie der macOS-Finder.
/// </summary>
public partial class FinderWindow : GlassWindow
{
    public const string Home = "::home", Gallery = "::gallery", ThisPc = "::thispc", Network = "::network", Apps = "::apps", SearchResults = "::search";

    private sealed class Tab { public required string Location; public string? SearchBase; public readonly Stack<string> Back = new(), Forward = new(); }

    private static readonly List<FinderWindow> OpenWindows = new();
    public static IReadOnlyList<FinderWindow> All => OpenWindows;
    public static event Action? WindowsChanged;

    // Jedes Fenster hat seine eigene Ansicht; neue Fenster beginnen mit der zuletzt gewählten
    private static bool _lastPreview, _lastHidden;
    private bool _showPreview = _lastPreview, _showHidden = _lastHidden;
    private string _viewMode = "Icons";

    private readonly List<Tab> _tabs = new();
    private Tab _tab = null!;
    private readonly DispatcherTimer _reload = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private readonly DispatcherTimer _searchDelay = new() { Interval = TimeSpan.FromMilliseconds(450) };
    private readonly DispatcherTimer _deviceDelay = new() { Interval = TimeSpan.FromMilliseconds(700) };
    /// <summary>Wie am Mac: auf den Namen eines schon markierten Eintrags klicken, kurz warten – dann umbenennen.</summary>
    private readonly DispatcherTimer _clickRename = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private FileItem? _renameCandidate, _renameArmed;
    private readonly MarqueeSelector _iconMarquee, _listMarquee;
    private FileSystemWatcher? _watcher;
    private CancellationTokenSource? _loadCts, _searchCts;
    private List<FileItem> _items = new(), _shown = new();
    private string _sortKey = "Name";
    /// <summary>Downloads sortiert wie bei Windows nach „zuletzt heruntergeladen“, solange man nicht selbst sortiert.</summary>
    private bool _autoSort;
    private bool _sortDesc, _dragArmed, _suppressSidebar;
    private Point _dragStart;
    private FileItem? _collapseTo;
    private string? _pendingSelect, _renameAfterLoad;

    private string _current => _tab.Location;
    public string CurrentPath => _current;
    private bool IsReal => !_current.StartsWith("::");

    public FinderWindow(string? path = null)
    {
        InitializeComponent();
        _tab = new Tab { Location = path ?? Home };
        _tabs.Add(_tab);
        _keepInSession = path is null;
        Activated += (_, _) => _mostRecent = this;
        _reload.Tick += (_, _) => { _reload.Stop(); Load(keepSelection: true); };
        _clickRename.Tick += (_, _) =>
        {
            _clickRename.Stop();
            if (_renameArmed is { } r && SelectedItems() is { Count: 1 } one && ReferenceEquals(one[0], r) && r.IsRealFile) r.IsRenaming = true;
            _renameArmed = null;
        };
        _searchDelay.Tick += (_, _) => { _searchDelay.Stop(); StartDeepSearch(); };
        _deviceDelay.Tick += (_, _) => { _deviceDelay.Stop(); BuildSidebar(); if (_current == ThisPc) Load(true); };

        _iconMarquee = NewMarquee(IconView);
        _listMarquee = NewMarquee(ListViewCtl);
        foreach (var view in new ListBox[] { IconView, ListViewCtl, GalleryStrip }) Wire(view);
        SetUpColumns();
        PreviewKeyDown += OnKey;
        DragOver += OnDragOver;
        Drop += OnDrop;
        FileItem.Renamed += OnRenamed;

        _viewMode = App.Settings.Finder.ViewMode is "List" or "Columns" or "Gallery" ? App.Settings.Finder.ViewMode : "Icons";
        // Seitentasten der Maus: zurück und vorwärts wie im Windows-Explorer
        PreviewMouseDown += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.XButton1) { GoBack(); e.Handled = true; }
            else if (e.ChangedButton == MouseButton.XButton2) { GoForward(); e.Handled = true; }
        };
        Loaded += (_, _) =>
        {
            OpenWindows.Add(this);
            _mostRecent ??= this;
            WindowsChanged?.Invoke();
            SessionChanged();
            HwndSource.FromHwnd(Handle)?.AddHook(DeviceHook);
            BuildSidebar();
            BuildTabs();
            _columnSwipe = SwipeScroll.Attach(ColumnScroller);
            SwipeScroll.Attach(TabScroller);
            TabScroller.PreviewMouseMove += TabStrip_PreviewMouseMove;
            _spring.Tick += (_, _) => { _spring.Stop(); if (_springTab is { } st && _tabs.Contains(st)) SwitchTab(st); };
            TabScroller.PreviewMouseLeftButtonUp += (_, _) => { _pressedTab = null; if (TabScroller.IsMouseCaptured) TabScroller.ReleaseMouseCapture(); };
            if (FindScroll(GalleryStrip) is { } strip) _gallerySwipe = SwipeScroll.Attach(strip);
            // In der Liste bedeutet Ziehen weiter "auswählen" – dort wischen Touchpad und Shift+Mausrad
            if (FindScroll(ListViewCtl) is { } rows) _listSwipe = SwipeScroll.Attach(rows, drag: false);
            SetView(_viewMode);
            ShowPreviewPane();
            ShowLocation();
            _ = SeedRecentFoldersAsync();
        };
        Closing += (_, _) => { if (OpenWindows.Count == 1 && !_closedJustNow) SaveSession(); if (IsReal) NoteRecent(_current); };
        Closed += (_, _) =>
        {
            _closed = true;
            foreach (var t in new[] { _reload, _searchDelay, _deviceDelay, _spring }) t.Stop();
            FileItem.Renamed -= OnRenamed;
            _watcher?.Dispose();
            _loadCts?.Cancel();
            _searchCts?.Cancel();
            OpenWindows.Remove(this);
            if (_mostRecent == this) _mostRecent = OpenWindows.LastOrDefault();
            _closedJustNow = true;
            WindowsChanged?.Invoke();
            SessionChanged();
            // Listen leeren: Sonst läuft ein interner Aufräum-Zeitgeber der WPF-Listen weiter
            // und hält das geschlossene Fenster samt aller Dateien im Speicher fest.
            foreach (var list in new ItemsControl[] { IconView, ListViewCtl, GalleryStrip }) list.ItemsSource = null;
            foreach (var list in ColumnHost.Children.OfType<ItemsControl>()) list.ItemsSource = null;
            ColumnHost.Children.Clear();
            _items = new();
            Dispatcher.BeginInvoke(() => Content = null, DispatcherPriority.Background);
            if (OpenWindows.Count == 0) { IconService.TrimFileIcons(); MemoryService.Schedule(); }
        };
    }

    private MarqueeSelector NewMarquee(ListBox list) => new(list,
        () => list.Items.OfType<FileItem>().Select(i => (list.ItemContainerGenerator.ContainerFromItem(i) as FrameworkElement, i)).Where(p => p.Item1 is not null).Select(p => (p.Item1!, p.i)),
        selected => ApplySelection(list, selected));

    private static void ApplySelection(ListBox list, IReadOnlyList<FileItem> items)
    {
        var wanted = items.ToHashSet();
        foreach (var s in list.SelectedItems.OfType<FileItem>().Where(i => !wanted.Contains(i)).ToList()) list.SelectedItems.Remove(s);
        var have = list.SelectedItems.OfType<FileItem>().ToHashSet();
        foreach (var i in items.Where(i => !have.Contains(i))) list.SelectedItems.Add(i);
    }

    private void Wire(ListBox view)
    {
        view.SelectionChanged += (_, _) => OnSelectionChanged(view);
        view.PreviewMouseRightButtonDown += View_RightButtonDown;
        view.PreviewMouseLeftButtonDown += View_LeftButtonDown;
        view.PreviewMouseLeftButtonUp += View_LeftButtonUp;
        view.PreviewMouseDown += View_MiddleDown;
        view.PreviewMouseMove += View_MouseMove;
    }

    private nint DeviceHook(nint hwnd, int msg, nint w, nint l, ref bool handled)
    {
        if (msg == 0x0219) { _deviceDelay.Stop(); _deviceDelay.Start(); } // USB-Stick ein-/ausgesteckt
        else if (msg == 0x020E) // seitlich wischen auf dem Touchpad / Seitenrad der Maus
        {
            double delta = (short)((w.ToInt64() >> 16) & 0xFFFF);
            var swipe = _viewMode switch { "Columns" => _columnSwipe, "Gallery" => _gallerySwipe, "List" => _listSwipe, _ => null };
            if (swipe is not null) { swipe.Nudge(delta); handled = true; }
        }
        return 0;
    }

    private SwipeScroll? _columnSwipe, _gallerySwipe, _listSwipe;
    private FileItem? _pressedItem;

    /// <summary>Auswahl erst beim Loslassen: So kann man auch auf einem Eintrag zum Wischen ansetzen.</summary>
    private void SelectPressedItem(ListBox list, MouseButtonEventArgs e, ScrollViewer? scroller)
    {
        if (_pressedItem is not { } item) return;
        _pressedItem = null;
        if (SwipeScroll.IsSwipe(e.GetPosition(this) - _dragStart) && scroller is not { ScrollableWidth: <= 0 }) return;
        list.SelectedItems.Clear();
        list.SelectedItem = item;
        (list.ItemContainerGenerator.ContainerFromItem(item) as UIElement)?.Focus();
    }

    private void Column_LeftDown(object sender, MouseButtonEventArgs e)
    {
        _pressedItem = null;
        if (e.ClickCount > 1 || Keyboard.Modifiers != ModifierKeys.None || Within<TextBox>(e) || Within<ScrollBar>(e) || ItemFromEvent(e) is not { } item) return;
        _pressedItem = item;
        _dragStart = e.GetPosition(this);
        e.Handled = true;
    }

    private static ScrollViewer? FindScroll(DependencyObject root)
    {
        (root as FrameworkElement)?.ApplyTemplate();
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is ScrollViewer s) return s;
            if (FindScroll(c) is { } found) return found;
        }
        return null;
    }

    private void OnRenamed() => Load(keepSelection: true);

    // ================= Einstiege =================

    public static FinderWindow OpenNew(string? path = null)
    {
        var w = new FinderWindow(path);
        var last = OpenWindows.LastOrDefault();
        if (last is not null && last.WindowState == WindowState.Normal) { w.WindowStartupLocation = WindowStartupLocation.Manual; w.Left = last.Left + 28; w.Top = last.Top + 28; }
        else w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        w.Show();
        w.Activate();
        Dispatcher.CurrentDispatcher.BeginInvoke(() => { if (w.Handle != 0) Win.Activate(w.Handle); }, DispatcherPriority.Loaded);
        return w;
    }

    // ---------------- Zurückkehren und Tabs merken ----------------

    private static FinderWindow? _mostRecent;
    private static DispatcherTimer? _sessionTimer;
    /// <summary>Beim Beenden schließen alle Fenster kurz nacheinander: dann gilt der Stand davor, nicht nur das letzte.</summary>
    private static bool _closedJustNow;
    /// <summary>Fenster, die nur für einen einzelnen Ordner aufgingen, überschreiben die gemerkten Tabs nicht.</summary>
    private bool _keepInSession;

    public static FinderWindow? MostRecent => _mostRecent;

    /// <summary>Zurück zu Explore 26: das zuletzt benutzte Fenster, sonst die gemerkten Fenster mit allen Tabs, sonst ein neues.</summary>
    public static FinderWindow Return()
    {
        if (_mostRecent is { } open)
        {
            if (open.WindowState == WindowState.Minimized) Win.Activate(open.Handle);
            open.Activate();
            open.Dispatcher.BeginInvoke(() => { if (open.Handle != 0) Win.Activate(open.Handle); }, DispatcherPriority.Loaded);
            return open;
        }
        FinderWindow? last = null;
        foreach (var s in App.Settings.Finder.Session.Where(s => s.Tabs.Count > 0).ToList()) last = Restore(s);
        return last ?? OpenNew();
    }

    private static FinderWindow Restore(FinderSession s)
    {
        var w = new FinderWindow { _viewMode = s.ViewMode is "List" or "Columns" or "Gallery" ? s.ViewMode : "Icons" };
        w._tabs.Clear();
        foreach (var t in s.Tabs) w._tabs.Add(new Tab { Location = NearestExisting(t) });
        w._tab = w._tabs[Math.Clamp(s.Active, 0, w._tabs.Count - 1)];
        if (s.Width >= w.MinWidth && s.Height >= w.MinHeight) { w.Width = s.Width; w.Height = s.Height; }
        // Nur an die alte Stelle, wenn dort noch ein Bildschirm ist
        bool visible = s.Left + 80 < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth && s.Left + w.Width - 80 > SystemParameters.VirtualScreenLeft
            && s.Top >= SystemParameters.VirtualScreenTop && s.Top + 60 < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight;
        if (visible && s.Width > 0) { w.WindowStartupLocation = WindowStartupLocation.Manual; w.Left = s.Left; w.Top = s.Top; }
        else w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        w.Show();
        w.Activate();
        w.Dispatcher.BeginInvoke(() => { if (w.Handle != 0) Win.Activate(w.Handle); }, DispatcherPriority.Loaded);
        return w;
    }

    /// <summary>Gibt es den Ordner nicht mehr (USB-Stick ab, gelöscht), der nächste vorhandene darüber, sonst Start.</summary>
    public static string NearestExisting(string location)
    {
        if (location.StartsWith("::") || location.StartsWith(@"\\")) return location; // Netzwerk nicht beim Öffnen abwarten
        for (string? p = location; !string.IsNullOrEmpty(p); p = Path.GetDirectoryName(p.TrimEnd('\\')))
            if (Directory.Exists(p)) return p;
        return Home;
    }

    public IReadOnlyList<string> TabLocations => _tabs.Select(t => t.Location == SearchResults ? t.SearchBase ?? Home : t.Location).ToList();

    private static void SessionChanged()
    {
        if (_sessionTimer is null)
        {
            _sessionTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _sessionTimer.Tick += (_, _) => { _sessionTimer.Stop(); _closedJustNow = false; SaveSession(); };
        }
        _sessionTimer.Stop();
        _sessionTimer.Start();
    }

    /// <summary>Ist kein Fenster mehr offen, bleibt der letzte Stand stehen – genau der kommt beim Zurückkehren wieder.</summary>
    public static void SaveSession()
    {
        var keep = OpenWindows.Where(w => w._keepInSession || w._tabs.Count > 1).ToList();
        if (keep.Count == 0) return;
        App.Settings.Finder.Session = keep.Select(w =>
        {
            var b = w.WindowState == WindowState.Normal ? new Rect(w.Left, w.Top, w.ActualWidth, w.ActualHeight) : w.RestoreBounds;
            if (b.IsEmpty) b = new Rect(0, 0, 0, 0);
            return new FinderSession { Tabs = w.TabLocations.ToList(), Active = Math.Max(0, w._tabs.IndexOf(w._tab)), ViewMode = w._viewMode, Left = b.Left, Top = b.Top, Width = b.Width, Height = b.Height };
        }).ToList();
        App.SaveSettings();
    }

    public static void Reveal(string path)
    {
        var dir = Path.GetDirectoryName(path.TrimEnd('\\'));
        if (dir is null) return;
        OpenNew(dir)._pendingSelect = path;
    }

    // ================= Seitenleiste =================

    private static string Sf(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
    private static string Downloads => Path.Combine(Sf(Environment.SpecialFolder.UserProfile), "Downloads");

    private static readonly (string Glyph, string Name, Func<string> Path)[] Standard =
    [
        ("\uE7F4", "Desktop", () => Sf(Environment.SpecialFolder.DesktopDirectory)),
        ("\uE896", "Downloads", () => Downloads),
        ("\uE8A5", "Dokumente", () => Sf(Environment.SpecialFolder.MyDocuments)),
        ("\uEB9F", "Bilder", () => Sf(Environment.SpecialFolder.MyPictures)),
        ("\uEC4F", "Musik", () => Sf(Environment.SpecialFolder.MyMusic)),
        ("\uE714", "Videos", () => Sf(Environment.SpecialFolder.MyVideos)),
    ];

    private static bool IsStandard(string p) => Standard.Any(s => Same(s.Path(), p));
    private static bool Same(string a, string b) => string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    private IEnumerable<string> RecentFolders() => App.Settings.Finder.RecentFolders.Where(p => Directory.Exists(p) && !IsStandard(p)).Take(4);

    private void BuildSidebar()
    {
        var selected = (Sidebar.SelectedItem as ListBoxItem)?.Tag as string;
        _suppressSidebar = true;
        Sidebar.Items.Clear();
        void Separator() => Sidebar.Items.Add(new ListBoxItem { Style = (Style)FindResource("SidebarHeader"), Content = new Border { Height = 1, Margin = new Thickness(0, 0, 10, 0), Background = (Brush)FindResource("SeparatorBrush") } });
        void Entry(string glyph, string name, string target, double indent = 0, DriveInfo? drive = null)
        {
            if (!target.StartsWith("::") && !Directory.Exists(target)) return;
            var item = new ListBoxItem
            {
                Tag = target,
                ToolTip = target.StartsWith("::") ? null : target,
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Margin = new Thickness(indent, 0, 0, 0),
                    Children = { new TextBlock { Text = glyph, Style = (Style)FindResource("SidebarGlyph") }, DriveLabel(name, drive, 140 - indent) },
                },
            };
            if (drive is not null) item.Height = 44; // Name, Balken und „… frei“ brauchen drei Zeilen
            item.PreviewMouseDown += (_, e) => { if (e.ChangedButton == MouseButton.Middle) { NewTab(target); e.Handled = true; } };
            item.PreviewMouseRightButtonUp += (_, e) => { SidebarMenu(item, target); e.Handled = true; };
            Sidebar.Items.Add(item);
        }

        Entry("\uE80F", "Start", Home);
        Entry("\uE91B", "Galerie", Gallery);
        Separator();
        foreach (var (glyph, name, path) in Standard) Entry(glyph, name, path());
        var recent = RecentFolders().ToList();
        if (recent.Count > 0) Separator();
        foreach (var p in recent) Entry("\uE8B7", Path.GetFileName(p.TrimEnd('\\')), p);
        Separator();
        Entry("\uE7F8", "Dieser PC", ThisPc);
        foreach (var d in DriveInfo.GetDrives().Where(d => d.IsReady)) Entry(d.DriveType == DriveType.Removable ? "\uE88E" : "\uEDA2", DriveName(d), d.RootDirectory.FullName, 14, d);
        Entry("\uE968", "Netzwerk", Network);
        Separator();
        Entry("\uE71D", "Programme", Apps);
        _suppressSidebar = false;
        if (selected is not null) SyncSidebar();
    }

    /// <summary>Name in der Seitenleiste; bei Laufwerken darunter ein dünner Füllstandsbalken mit „… frei“.</summary>
    private FrameworkElement DriveLabel(string name, DriveInfo? drive, double maxWidth)
    {
        var text = new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = maxWidth };
        if (drive is null) { text.VerticalAlignment = VerticalAlignment.Center; return text; }
        long total = 0, free = 0;
        try { total = drive.TotalSize; free = drive.AvailableFreeSpace; } catch (Exception) { }
        if (total <= 0) { text.VerticalAlignment = VerticalAlignment.Center; return text; }
        double used = 1 - (double)free / total;
        var bar = new ProgressBar { Height = 3, Minimum = 0, Maximum = 1, Value = used, Width = Math.Min(110, maxWidth), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 3, 0, 1), BorderThickness = new Thickness(0) };
        bar.SetResourceReference(ProgressBar.ForegroundProperty, used > 0.9 ? "DestructiveBrush" : "AccentBrush");
        bar.SetResourceReference(ProgressBar.BackgroundProperty, "SliderTrackBrush");
        var info = new TextBlock { Text = $"{FileItem.FormatSize(free)} frei von {FileItem.FormatSize(total)}", FontSize = 10, Opacity = 0.6 };
        return new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { text, bar, info } };
    }

    private static string DriveName(DriveInfo d)
    {
        string label;
        try { label = string.IsNullOrWhiteSpace(d.VolumeLabel) ? (d.DriveType == DriveType.Removable ? "USB-Laufwerk" : "Lokaler Datenträger") : d.VolumeLabel; }
        catch (Exception) { label = "Laufwerk"; }
        return $"{label} ({d.Name.TrimEnd('\\')})";
    }

    private void SidebarMenu(ListBoxItem item, string target)
    {
        var m = new ContextMenu { PlacementTarget = item };
        m.Items.Add(Mi("Öffnen", () => Navigate(target)));
        m.Items.Add(Mi("In neuem Tab öffnen", () => NewTab(target)));
        m.Items.Add(Mi("In neuem Fenster öffnen", () => OpenNew(target)));
        if (!target.StartsWith("::"))
        {
            m.Items.Add(new Separator());
            m.Items.Add(Mi("Als Pfad kopieren", () => Clipboard.SetText($"\"{target.TrimEnd('\\')}\"")));
            m.Items.Add(Mi("Eigenschaften", () => ShellActions.ShowProperties(target)));
        }
        m.IsOpen = true;
    }

    private void Sidebar_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_suppressSidebar && Sidebar.SelectedItem is ListBoxItem { Tag: string target }) Navigate(target);
    }

    private void SyncSidebar()
    {
        _suppressSidebar = true;
        Sidebar.SelectedItem = Sidebar.Items.OfType<ListBoxItem>().FirstOrDefault(i => i.Tag is string t && Same(t, _current));
        _suppressSidebar = false;
    }

    private void NoteRecent(string path)
    {
        if (!Directory.Exists(path) || IsStandard(path) || Path.GetPathRoot(path) is { } root && Same(root, path)) return;
        var list = App.Settings.Finder.RecentFolders;
        list.RemoveAll(p => Same(p, path));
        list.Insert(0, path);
        if (list.Count > 12) list.RemoveRange(12, list.Count - 12);
        App.SaveSettings();
        foreach (var w in OpenWindows) w.BuildSidebar();
    }

    private async Task SeedRecentFoldersAsync()
    {
        var list = App.Settings.Finder.RecentFolders;
        if (list.Count >= 4) return;
        var found = await Task.Run(() =>
        {
            var result = new List<string>();
            try
            {
                foreach (var lnk in new DirectoryInfo(Sf(Environment.SpecialFolder.Recent)).EnumerateFiles("*.lnk").OrderByDescending(f => f.LastWriteTime).Take(40))
                    if (AppCatalog.ResolveShortcut(lnk.FullName) is { } t && Directory.Exists(t)) result.Add(t);
            }
            catch (Exception) { }
            return result;
        });
        foreach (var f in found.Where(f => !IsStandard(f) && !list.Any(l => Same(l, f))).Take(4 - list.Count)) list.Add(f);
        BuildSidebar();
    }

    // ================= Tabs =================

    private static string TitleOf(string location) => location switch
    {
        Home => "Start", Gallery => "Galerie", ThisPc => "Dieser PC", Network => "Netzwerk", Apps => "Programme", SearchResults => "Suche",
        _ => Path.GetFileName(location.TrimEnd('\\')) is { Length: > 0 } n ? n : location,
    };

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern nint SendMessage(nint hwnd, int msg, nint w, nint l);
    private const int WM_NCLBUTTONDOWN = 0xA1, HTCAPTION = 2;
    private Tab? _pressedTab;
    private Point _tabPress;
    private Tab? _springTab;
    private readonly DispatcherTimer _spring = new() { Interval = TimeSpan.FromMilliseconds(550) };

    /// <summary>Tabs wie im Finder: gleich breit, Titel mittig, das ✕ erscheint beim Überfahren links.</summary>
    private void BuildTabs()
    {
        if (_tabs.Count > 1) _keepInSession = true;
        if (IsLoaded) SessionChanged();
        TabStrip.Children.Clear();
        foreach (var tab in _tabs)
        {
            bool active = tab == _tab;
            var t = tab;
            var close = new Border
            {
                Width = 16, Height = 16, CornerRadius = new CornerRadius(8), Background = Brushes.Transparent, Visibility = Visibility.Hidden,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, ToolTip = "Tab schließen",
                Child = new TextBlock { Text = "\uE711", FontFamily = (FontFamily)FindResource("SymbolFont"), FontSize = 7.5, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
            close.MouseEnter += (_, _) => close.SetResourceReference(Border.BackgroundProperty, "HoverFillBrush");
            close.MouseLeave += (_, _) => close.Background = Brushes.Transparent;
            var title = new TextBlock
            {
                Text = TitleOf(tab.Location), TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(20, 0, 20, 0), FontSize = 12, FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal, Opacity = active ? 1 : 0.72,
            };
            var border = new Border
            {
                CornerRadius = new CornerRadius(8), Height = 28, Width = _tabs.Count == 1 ? 220 : 180, Margin = new Thickness(0, 0, 4, 3), Padding = new Thickness(5, 0, 5, 0),
                Child = new Grid { Children = { title, close } }, ToolTip = tab.Location.StartsWith("::") ? null : tab.Location, Background = Brushes.Transparent,
            };
            if (active) border.SetResourceReference(Border.BackgroundProperty, "GroupFillBrush");
            border.MouseEnter += (_, _) => { close.Visibility = Visibility.Visible; if (!active) border.SetResourceReference(Border.BackgroundProperty, "HoverFillBrush"); };
            border.MouseLeave += (_, _) => { close.Visibility = Visibility.Hidden; if (!active) border.Background = Brushes.Transparent; };
            WindowChrome.SetIsHitTestVisibleInChrome(border, true);
            border.MouseLeftButtonDown += (_, e) =>
            {
                e.Handled = true;
                if (IsInside(e.OriginalSource, close)) { CloseTab(t); return; }
                _pressedTab = t;
                _tabPress = PointToScreen(e.GetPosition(this));
                SwitchTab(t);
                TabScroller.CaptureMouse();
            };
            border.MouseDown += (_, e) => { if (e.ChangedButton == MouseButton.Middle) CloseTab(t); };
            // Datei über einen Tab halten öffnet ihn, loslassen legt sie in seinen Ordner
            border.AllowDrop = true;
            border.DragEnter += (_, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) { _springTab = t; _spring.Stop(); _spring.Start(); border.SetResourceReference(Border.BackgroundProperty, "SelectionBrush"); } };
            border.DragLeave += (_, _) => { _spring.Stop(); if (!active) border.Background = Brushes.Transparent; else border.SetResourceReference(Border.BackgroundProperty, "GroupFillBrush"); };
            border.DragOver += (_, e) =>
            {
                bool real = !t.Location.StartsWith("::") && Directory.Exists(t.Location);
                e.Effects = !real || !e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.None : e.KeyStates.HasFlag(DragDropKeyStates.ControlKey) ? DragDropEffects.Copy : DragDropEffects.Move;
                e.Handled = true;
            };
            border.Drop += (_, e) =>
            {
                _spring.Stop();
                e.Handled = true;
                e.Effects = DragDropEffects.Copy; // siehe OnDrop: nie „verschoben“ melden
                if (e.Data.GetData(DataFormats.FileDrop) is not string[] files || t.Location.StartsWith("::") || !Directory.Exists(t.Location)) return;
                bool sameDrive = string.Equals(Path.GetPathRoot(files[0]), Path.GetPathRoot(t.Location), StringComparison.OrdinalIgnoreCase);
                FileOps.Transfer(files, t.Location, move: sameDrive && !e.KeyStates.HasFlag(DragDropKeyStates.ControlKey));
                SwitchTab(t);
            };
            TabStrip.Children.Add(border);
        }
        var add = new Button { Style = (Style)FindResource("ToolbarButton"), Content = "\uE710", FontSize = 11, ToolTip = "Neuer Tab (Strg+T)", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 3) };
        add.Click += (_, _) => NewTab(Home);
        TabStrip.Children.Add(add);
        if (TabStrip.Children[_tabs.IndexOf(_tab)] is FrameworkElement current)
            Dispatcher.BeginInvoke(current.BringIntoView, DispatcherPriority.Loaded);
    }

    private static bool IsInside(object source, DependencyObject target)
    {
        for (var d = source as DependencyObject; d is Visual; d = VisualTreeHelper.GetParent(d))
            if (ReferenceEquals(d, target)) return true;
        return false;
    }

    /// <summary>Tab nach oben oder unten aus der Leiste ziehen: Er wird ein eigenes Fenster, das an der Maus hängt.</summary>
    private void TabStrip_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_pressedTab is not { } t) return;
        if (e.LeftButton != MouseButtonState.Pressed) { _pressedTab = null; return; }
        var now = PointToScreen(e.GetPosition(this));
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleY;
        if (Math.Abs(now.Y - _tabPress.Y) / dpi < 26) return;
        _pressedTab = null;
        if (TabScroller.IsMouseCaptured) TabScroller.ReleaseMouseCapture();
        if (_tabs.Count == 1) { DragWithTab(); return; }
        TearOff(t, now);
    }

    private void TearOff(Tab t, Point screen)
    {
        _tabs.Remove(t);
        if (t == _tab) { _tab = _tabs[0]; ShowLocation(); }
        BuildTabs();
        double sx = VisualTreeHelper.GetDpi(this).DpiScaleX, sy = VisualTreeHelper.GetDpi(this).DpiScaleY;
        var w = new FinderWindow(t.Location)
        {
            WindowStartupLocation = WindowStartupLocation.Manual, Width = Width, Height = Height,
            Left = screen.X / sx - 130, Top = screen.Y / sy - 18,
        };
        w._tabs.Clear();
        w._tabs.Add(t);
        w._tab = t;
        w.Show();
        w.Activate();
        w.Dispatcher.BeginInvoke(w.DragWithTab, DispatcherPriority.Input);
    }

    /// <summary>Das ganze Fenster hängt an der Maus. Lässt man es über der Tab-Leiste eines anderen Fensters los, wird es dort ein Tab.</summary>
    private void DragWithTab()
    {
        if (Mouse.LeftButton != MouseButtonState.Pressed || Handle == 0) return;
        ReleaseCapture();
        SendMessage(Handle, WM_NCLBUTTONDOWN, HTCAPTION, 0); // läuft, bis die Maustaste losgelassen wird
        MergeIfOverOtherTabs();
    }

    private void MergeIfOverOtherTabs()
    {
        if (_tabs.Count != 1 || !Win.GetCursorPos(out var p)) return;
        foreach (var other in OpenWindows.Where(o => o != this && o.IsVisible && o.WindowState != WindowState.Minimized))
        {
            var local = other.TabScroller.PointFromScreen(new Point(p.X, p.Y));
            if (local.X < -8 || local.Y < -14 || local.X > other.TabScroller.ActualWidth + 120 || local.Y > other.TabScroller.ActualHeight + 10) continue;
            var t = _tab;
            other._tabs.Add(t);
            other._tab = t;
            other.BuildTabs();
            other.ShowLocation();
            other.Activate();
            Close();
            return;
        }
    }

    private static UIElement Dock(TextBlock t) { DockPanel.SetDock(t, System.Windows.Controls.Dock.Right); return t; }

    private void NewTab(string location)
    {
        _tab = new Tab { Location = location };
        _tabs.Add(_tab);
        BuildTabs();
        ShowLocation();
    }

    private void SwitchTab(Tab t)
    {
        if (t == _tab) return;
        _tab = t;
        BuildTabs();
        ShowLocation();
    }

    private void CloseTab(Tab t)
    {
        if (_tabs.Count == 1) { Close(); return; }
        int i = _tabs.IndexOf(t);
        _tabs.Remove(t);
        if (t == _tab) { _tab = _tabs[Math.Min(i, _tabs.Count - 1)]; ShowLocation(); }
        BuildTabs();
    }

    // ================= Navigation =================

    private static bool IsNetworkHost(string p) => Regex.IsMatch(p, @"^\\\\[^\\]+\\?$");

    public void Navigate(string target, bool addHistory = true)
    {
        if (!target.StartsWith("::") && !IsNetworkHost(target) && !Directory.Exists(target))
        {
            Windows.MacAlert.Show(this, "Ort nicht gefunden", $"„{target}“ gibt es nicht. Überprüfe die Schreibweise.", Windows.AlertKind.Warning);
            SyncSidebar();
            return;
        }
        if (addHistory && !Same(_current, target)) { _tab.Back.Push(_current); _tab.Forward.Clear(); }
        // Die "letzten Ordner" ändern sich erst, wenn man einen Ordner wieder verlässt
        var left = _current;
        _tab.Location = target;
        if (!left.StartsWith("::") && !Same(left, target)) NoteRecent(left);
        BuildTabs();
        ShowLocation();
    }

    private void ShowLocation()
    {
        ClearSearch();
        Title = TitleOf(_current);
        BackButton.IsEnabled = _tab.Back.Count > 0;
        ForwardButton.IsEnabled = _tab.Forward.Count > 0;
        UpButton.IsEnabled = IsReal && Directory.GetParent(_current.TrimEnd('\\')) is not null || _current is Gallery or Network or Apps;
        EndAddressEdit();
        SyncSidebar();
        BuildPathBar();
        Watch();
        Load(keepSelection: false);
    }

    private void Back_Click(object sender, RoutedEventArgs e) => GoBack();
    private void Forward_Click(object sender, RoutedEventArgs e) => GoForward();
    private void Up_Click(object sender, RoutedEventArgs e) => GoUp();
    private void Refresh_Click(object sender, RoutedEventArgs e) { BuildSidebar(); Load(true); }

    private void GoBack()
    {
        if (_tab.Back.Count == 0) return;
        _tab.Forward.Push(_current);
        Navigate(_tab.Back.Pop(), addHistory: false);
    }

    private void GoForward()
    {
        if (_tab.Forward.Count == 0) return;
        _tab.Back.Push(_current);
        Navigate(_tab.Forward.Pop(), addHistory: false);
    }

    private void GoUp()
    {
        if (!IsReal) { if (_current is not (Home or ThisPc)) Navigate(Home); return; }
        var parent = Directory.GetParent(_current.TrimEnd('\\'));
        if (parent is null) { Navigate(ThisPc); return; }
        _pendingSelect = _current;
        Navigate(parent.FullName);
    }

    // ---------- Windows-Pfadleiste ----------

    private void BuildPathBar()
    {
        PathBar.Children.Clear();
        void Crumb(string text, string? target)
        {
            if (PathBar.Children.Count > 0)
                PathBar.Children.Add(new TextBlock { Text = "\uE76C", FontFamily = (FontFamily)FindResource("SymbolFont"), FontSize = 8, Opacity = 0.5, Margin = new Thickness(6, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
            var t = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Arrow, FontSize = 12 };
            if (target is not null) t.MouseLeftButtonDown += (_, e) => { Navigate(target); e.Handled = true; };
            PathBar.Children.Add(t);
        }
        if (!IsReal) { Crumb(TitleOf(_current), null); return; }
        var parts = new List<string>();
        for (var d = new DirectoryInfo(_current); d is not null; d = d.Parent) parts.Insert(0, d.FullName);
        foreach (var p in parts) Crumb(Path.GetFileName(p.TrimEnd('\\')) is { Length: > 0 } n ? n : p.TrimEnd('\\'), p);
    }

    private void Address_MouseDown(object sender, MouseButtonEventArgs e) { BeginAddressEdit(); e.Handled = true; }

    private void BeginAddressEdit()
    {
        PathBar.Visibility = Visibility.Hidden;
        AddressBox.Visibility = Visibility.Visible;
        AddressBox.Text = IsReal ? _current : TitleOf(_current);
        AddressBox.Focus();
        Keyboard.Focus(AddressBox);
        AddressBox.SelectAll();
    }

    private void EndAddressEdit()
    {
        AddressBox.Visibility = Visibility.Collapsed;
        PathBar.Visibility = Visibility.Visible;
    }

    private void Address_LostFocus(object sender, KeyboardFocusChangedEventArgs e) => EndAddressEdit();

    private void Address_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { EndAddressEdit(); e.Handled = true; return; }
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        var text = Environment.ExpandEnvironmentVariables(AddressBox.Text.Trim().Trim('"'));
        EndAddressEdit();
        if (text.Length == 0) return;
        var named = new[] { Home, Gallery, ThisPc, Network, Apps }.FirstOrDefault(l => TitleOf(l).Equals(text, StringComparison.OrdinalIgnoreCase));
        if (named is not null) Navigate(named);
        else if (File.Exists(text)) ShellActions.Launch(text);
        else Navigate(text);
    }

    // ================= Laden =================

    /// <summary>Nach dem Schließen nichts mehr laden oder überwachen – sonst hält sich das Fenster selbst im Speicher.</summary>
    private bool _closed;

    private void Watch()
    {
        _watcher?.Dispose();
        _watcher = null;
        if (_closed || !IsReal || IsNetworkHost(_current)) return;
        try
        {
            _watcher = new FileSystemWatcher(_current) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size | NotifyFilters.LastWrite, EnableRaisingEvents = true };
            void Changed() => Dispatcher.BeginInvoke(() => { if (_closed) return; _reload.Stop(); _reload.Start(); });
            _watcher.Created += (_, _) => Changed();
            _watcher.Deleted += (_, _) => Changed();
            _watcher.Changed += (_, _) => Changed();
            _watcher.Renamed += (_, _) => Changed();
        }
        catch (Exception ex) { Log.Warn($"Ordner wird nicht überwacht: {_current}", ex); }
    }

    private async void Load(bool keepSelection)
    {
        // Wird z. B. von einer Dateiüberwachung angestoßen: immer im Oberflächen-Thread weitermachen
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(() => Load(keepSelection)); return; }
        if (_closed) return;
        _loadCts?.Cancel();
        var cts = _loadCts = new CancellationTokenSource();
        var selected = keepSelection ? SelectedPaths().ToHashSet(StringComparer.OrdinalIgnoreCase) : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (_pendingSelect is not null) { selected.Add(_pendingSelect); _pendingSelect = null; }
        var target = _current;
        var tab = _tab;
        // Suchergebnisse sind kein Ordner: neu laden heißt, dieselbe Suche noch einmal ausführen
        if (target == SearchResults) { if (SearchBox.Text.Trim().Length >= 2) StartDeepSearch(); else Navigate(_tab.SearchBase ?? Home, addHistory: false); return; }
        if (!keepSelection) { _items = new(); ApplyView(); EmptyText.Visibility = Visibility.Collapsed; }
        StatusText.Text = Loc.T("Wird geladen …");
        List<FileItem> items;
        string? error = null;
        try
        {
            if (target == Apps) { await SearchService.RefreshAppsAsync(); items = AppItems(); }
            else if (target == Network || IsNetworkHost(target))
            {
                var ns = target == Network ? "shell:NetworkPlacesFolder" : target.TrimEnd('\\');
                items = await IconService.RunSta(() => ShellItems(ns));
            }
            else items = await Task.Run(() => Enumerate(target, cts.Token), cts.Token);
        }
        catch (OperationCanceledException) { return; }
        catch (UnauthorizedAccessException) { items = new(); error = "Kein Zugriff auf diesen Ordner."; }
        catch (Exception ex) { items = new(); error = ex.Message; Log.Warn($"Ordner nicht lesbar: {target}", ex); }
        if (cts.IsCancellationRequested || tab != _tab || target != _current) return;
        _items = items;
        ApplyView(selected);
        _ = FillFolderSizesAsync(items, cts.Token);
        if (error is not null) StatusText.Text = error;
        if (_renameAfterLoad is { } r)
        {
            _renameAfterLoad = null;
            if (_items.FirstOrDefault(i => Same(i.Path, r)) is { } item) item.IsRenaming = true;
        }
    }

    /// <summary>Ordnergrößen nach und nach im Hintergrund ausrechnen (bricht beim Ordnerwechsel ab).</summary>
    private static async Task FillFolderSizesAsync(List<FileItem> items, CancellationToken ct)
    {
        foreach (var folder in items.Where(i => i.IsFolder && i.IsRealFile).Take(400).ToList())
        {
            if (ct.IsCancellationRequested) return;
            long? size;
            try { size = await Task.Run(() => FolderSize(folder.Path, ct), ct); }
            catch (OperationCanceledException) { return; }
            if (ct.IsCancellationRequested) return;
            folder.FolderBytes = size;
        }
    }

    private static long? FolderSize(string path, CancellationToken ct)
    {
        long sum = 0;
        var stop = DateTime.Now.AddSeconds(4);
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        try
        {
            foreach (var file in new DirectoryInfo(path).EnumerateFiles("*", options))
            {
                sum += file.Length; // bei OneDrive-Dateien die echte Größe, ohne sie herunterzuladen
                if (ct.IsCancellationRequested || DateTime.Now > stop) return null;
            }
        }
        catch (Exception) { return null; }
        return sum;
    }

    private static List<FileItem> AppItems() => SearchService.AllApps
        .Select(a => new FileItem { Path = a.Target, Name = a.Title, Type = FileItemType.App }).ToList();

    /// <summary>Inhalt von Shell-Orten, die kein normaler Ordner sind (Netzwerk, Freigaben eines PCs).</summary>
    private static List<FileItem> ShellItems(string ns)
    {
        var list = new List<FileItem>();
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
        try
        {
            dynamic? folder = shell.NameSpace(ns);
            if (folder is null) return list;
            foreach (dynamic it in folder.Items())
            {
                string path = it.Path, name = it.Name;
                if (path.StartsWith(@"\\")) list.Add(new FileItem { Path = path, Name = name, IsFolder = true });
            }
        }
        finally { Marshal.ReleaseComObject(shell); }
        return list;
    }

    private static readonly string[] PictureExt = [".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".heic", ".tif", ".tiff"];

    private static List<FileItem> Enumerate(string target, CancellationToken ct)
    {
        var list = new List<FileItem>();
        switch (target)
        {
            case Home:
                foreach (var (_, _, path) in Standard)
                    if (Directory.Exists(path()) && FileItem.From(new DirectoryInfo(path())) is { } f) list.Add(f);
                foreach (var p in App.Settings.Finder.RecentFolders.Where(Directory.Exists).Where(p => !IsStandard(p)).Take(4))
                    if (FileItem.From(new DirectoryInfo(p)) is { } f) list.Add(f);
                foreach (var lnk in new DirectoryInfo(Sf(Environment.SpecialFolder.Recent)).EnumerateFiles("*.lnk").OrderByDescending(f => f.LastWriteTime).Take(60))
                {
                    ct.ThrowIfCancellationRequested();
                    var t = AppCatalog.ResolveShortcut(lnk.FullName);
                    if (t is not null && File.Exists(t) && FileItem.From(new FileInfo(t), Path.GetDirectoryName(t)) is { } fi) list.Add(fi);
                    if (list.Count > 40) break;
                }
                return list.DistinctBy(i => i.Path, StringComparer.OrdinalIgnoreCase).ToList();
            case Gallery:
                var opts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 8 };
                foreach (var f in new DirectoryInfo(Sf(Environment.SpecialFolder.MyPictures)).EnumerateFiles("*", opts))
                {
                    ct.ThrowIfCancellationRequested();
                    if (PictureExt.Contains(f.Extension.ToLowerInvariant()) && FileItem.From(f, f.DirectoryName) is { } fi) list.Add(fi);
                    if (list.Count >= 1500) break;
                }
                return list;
            case ThisPc:
                foreach (var d in DriveInfo.GetDrives())
                {
                    long total = 0, free = 0;
                    bool ready = d.IsReady;
                    if (ready) { try { total = d.TotalSize; free = d.AvailableFreeSpace; } catch (Exception) { ready = false; } }
                    list.Add(new FileItem
                    {
                        Path = d.RootDirectory.FullName, Name = ready ? DriveName(d) : $"Laufwerk ({d.Name.TrimEnd('\\')})", IsFolder = true, Type = FileItemType.Drive,
                        Removable = d.DriveType == DriveType.Removable, DriveUsed = total > 0 ? 1 - (double)free / total : 0,
                        DriveText = ready ? $"{FileItem.FormatSize(free)} frei von {FileItem.FormatSize(total)}" : "Nicht bereit",
                    });
                }
                return list;
        }
        foreach (var info in new DirectoryInfo(target).EnumerateFileSystemInfos("*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0 }))
        {
            ct.ThrowIfCancellationRequested();
            if (info.Name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
            if (FileItem.From(info) is { } fi) list.Add(fi);
        }
        return list;
    }

    private string? _sortedFor;

    /// <summary>„Downloads“ beginnt mit dem Neuesten – auch nach einem Tabwechsel. Eine eigene Wahl gilt, bis man den Ort wechselt.</summary>
    private void SortForLocation()
    {
        if (_sortedFor is { } last && Same(last, _current)) return;
        _sortedFor = _current;
        if (Same(_current, Downloads)) { if (_sortKey == "Name") { _sortKey = "Added"; _sortDesc = true; _autoSort = true; } }
        else if (_autoSort) { _sortKey = "Name"; _sortDesc = false; _autoSort = false; }
    }

    private IEnumerable<FileItem> Sorted(IEnumerable<FileItem> items)
    {
        if (_current is Home or ThisPc or Network) return items;
        string sort = _current == Gallery ? "Date" : _sortKey;
        bool desc = _current == Gallery || _sortDesc;
        Func<FileItem, object> key = sort switch { "Date" => i => i.Modified, "Added" => i => i.Created, "Size" => i => i.Size, "Kind" => i => i.Kind, "Location" => i => i.Location ?? "", _ => i => i.Name };
        // In „Downloads“ zählt nur, was zuletzt dazukam: Ordner stehen dann nicht vorneweg
        bool mixed = sort is "Added" or "Date" && Same(_current, Downloads);
        var ordered = items.OrderByDescending(i => !mixed && i.IsFolder);
        var sorted = desc ? ordered.ThenByDescending(key, Comparer<object>.Create(Compare)) : ordered.ThenBy(key, Comparer<object>.Create(Compare));
        return sort == "Name" ? sorted : sorted.ThenBy(i => i.Name, Natural); // gleiche Art oder Größe: nach Name
    }

    /// <summary>Wie im Explorer: „Titel 2“ steht vor „Titel 10“.</summary>
    public static readonly StringComparer Natural = StringComparer.Create(System.Globalization.CultureInfo.CurrentCulture, System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.NumericOrdering);

    private static int Compare(object? a, object? b) => (a, b) switch
    {
        (string x, string y) => Natural.Compare(x, y),
        (IComparable x, _) => x.CompareTo(b),
        _ => 0,
    };

    private void ApplyView(ICollection<string>? select = null)
    {
        SortForLocation();
        var filter = SearchBox.Text.Trim();
        IEnumerable<FileItem> q = _items;
        if (!_showHidden) q = q.Where(i => !i.IsHidden);
        if (filter.Length > 0 && _current != SearchResults) q = q.Where(i => i.Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase));
        _shown = Sorted(q).ToList();
        IconView.ItemsSource = _shown;
        ListViewCtl.ItemsSource = _shown;
        GalleryStrip.ItemsSource = _shown;
        if (_viewMode == "Columns") BuildColumns();
        if (select is { Count: > 0 } && ActiveSelector() is ListBox lb)
        {
            lb.SelectedItems.Clear();
            foreach (var it in _shown.Where(i => select.Contains(i.Path))) lb.SelectedItems.Add(it);
            if (lb.SelectedItem is not null) lb.ScrollIntoView(lb.SelectedItem);
        }
        ShowSortArrow();
        EmptyText.Visibility = _shown.Count == 0 && _viewMode != "Columns" ? Visibility.Visible : Visibility.Collapsed;
        EmptyText.Text = Loc.T(filter.Length > 0 ? "Keine Treffer." : _current == Network ? "Keine Netzwerkgeräte gefunden." : "Dieser Ordner ist leer.");
        UpdateStatus();
    }

    private void UpdateStatus()
    {
        var sel = SelectedItems();
        string text = $"{_shown.Count} Elemente";
        if (sel.Count > 0)
        {
            text += $"   ·   {sel.Count} ausgewählt";
            long size = sel.Where(i => !i.IsFolder).Sum(i => i.Size);
            if (size > 0) text += $", {FileItem.FormatSize(size)}";
        }
        if (IsReal && !_current.StartsWith(@"\\"))
        {
            try
            {
                var drive = new DriveInfo(Path.GetPathRoot(_current)!);
                if (drive.IsReady) text += $"   ·   {FileItem.FormatSize(drive.AvailableFreeSpace)} verfügbar";
            }
            catch (Exception) { }
        }
        StatusText.Text = text;
    }

    // ================= Ansichten =================

    private void View_Checked(object sender, RoutedEventArgs e) { if (sender is RadioButton { Tag: string mode } && IsLoaded) SetView(mode); }

    private void SetView(string mode)
    {
        _viewMode = mode;
        if (IsLoaded) SessionChanged();
        if (App.Settings.Finder.ViewMode != mode) { App.Settings.Finder.ViewMode = mode; App.SaveSettings(); }
        (mode switch { "List" => ViewList, "Columns" => ViewColumns, "Gallery" => ViewGallery, _ => ViewIcons }).IsChecked = true;
        IconView.Visibility = mode == "Icons" ? Visibility.Visible : Visibility.Collapsed;
        ListViewCtl.Visibility = mode == "List" ? Visibility.Visible : Visibility.Collapsed;
        ColumnScroller.Visibility = mode == "Columns" ? Visibility.Visible : Visibility.Collapsed;
        GalleryView.Visibility = mode == "Gallery" ? Visibility.Visible : Visibility.Collapsed;
        if (mode == "Columns") BuildColumns();
        if (mode == "List") Dispatcher.BeginInvoke(() => { FillNameColumn(); ShowSortArrow(); }, DispatcherPriority.Loaded);
        if (mode == "Gallery" && GalleryStrip.SelectedIndex < 0 && _shown.Count > 0) GalleryStrip.SelectedIndex = 0;
    }

    private Selector ActiveSelector() => _viewMode switch
    {
        "List" => ListViewCtl,
        "Gallery" => GalleryStrip,
        "Columns" => ColumnHost.Children.OfType<ListBox>().LastOrDefault(l => l.SelectedItem is not null) ?? ColumnHost.Children.OfType<ListBox>().FirstOrDefault() as Selector ?? IconView,
        _ => IconView,
    };

    private List<FileItem> SelectedItems() => ActiveSelector() is ListBox lb ? lb.SelectedItems.OfType<FileItem>().ToList() : new();
    private IEnumerable<string> SelectedPaths() => SelectedItems().Select(i => i.Path);
    private List<string> SelectedFiles() => SelectedItems().Where(i => i.IsRealFile).Select(i => i.Path).ToList();

    private string KeyOf(GridViewColumn col) => col == ColDate ? "Date" : col == ColAdded ? "Added" : col == ColSize ? "Size" : col == ColKind ? "Kind" : col == LocationColumn ? "Location" : "Name";

    private bool _nameFixed;

    /// <summary>Spaltenbreiten wiederherstellen und merken. Der Name füllt den freien Platz, solange man ihn nicht selbst einstellt.</summary>
    private void SetUpColumns()
    {
        var saved = App.Settings.Finder.ColumnWidths;
        foreach (var col in new[] { ColName, ColDate, ColAdded, ColSize, ColKind })
            if (saved.TryGetValue(KeyOf(col), out var width) && width is >= 40 and < 2000) { col.Width = width; if (col == ColName) _nameFixed = true; }
        ListViewCtl.SizeChanged += (_, _) => FillNameColumn();
        ListViewCtl.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((_, e) =>
        {
            if ((e.OriginalSource as FrameworkElement)?.TemplatedParent is not GridViewColumnHeader { Column: { } col } || col == LocationColumn) return;
            if (col.ActualWidth < 40) col.Width = 40;
            App.Settings.Finder.ColumnWidths[KeyOf(col)] = col.ActualWidth;
            if (col == ColName) _nameFixed = true; else FillNameColumn();
            App.SaveSettings();
        }), true);
    }

    private void FillNameColumn()
    {
        if (_nameFixed || ListViewCtl.ActualWidth <= 0) return;
        double others = new[] { ColDate, ColAdded, ColSize, ColKind, LocationColumn }.Sum(c => c.Width);
        ColName.Width = Math.Max(200, ListViewCtl.ActualWidth - others - 34);
    }

    /// <summary>Kleiner Pfeil in der Spalte, nach der sortiert ist.</summary>
    private void ShowSortArrow()
    {
        if (_viewMode != "List") return;
        foreach (var h in Descendants<GridViewColumnHeader>(ListViewCtl).Where(h => h.Column is not null))
            h.Tag = KeyOf(h.Column) == _sortKey ? _sortDesc ? "\uE70D" : "\uE70E" : "";
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is T t) yield return t;
            foreach (var d in Descendants<T>(c)) yield return d;
        }
    }

    private void ListHeader_Click(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not GridViewColumnHeader { Column: { } col }) return;
        var key = KeyOf(col);
        if (_sortKey == key) _sortDesc = !_sortDesc; else { _sortKey = key; _sortDesc = key is "Date" or "Size" or "Added"; }
        _autoSort = false;
        ApplyView(SelectedPaths().ToList());
    }

    /// <summary>Geschlossen ist die Vorschau wirklich weg, sonst bliebe ihr Knopf mit der Tabulatortaste erreichbar.</summary>
    private void ShowPreviewPane()
    {
        PreviewColumn.Width = new GridLength(_showPreview ? 270 : 0);
        PreviewPane.Visibility = _showPreview ? Visibility.Visible : Visibility.Collapsed;
    }

    private void BuildColumns()
    {
        ColumnHost.Children.Clear();
        AddColumn(_shown, null);
        if (ColumnHost.Children[0] is ListBox first)
            Dispatcher.BeginInvoke(() => (first.ItemContainerGenerator.ContainerFromIndex(Math.Max(0, first.SelectedIndex)) as UIElement)?.Focus(), DispatcherPriority.Loaded);
    }

    private void AddColumn(IEnumerable<FileItem> items, string? folder)
    {
        var list = new ListBox
        {
            Style = (Style)FindResource("BareList"), ItemContainerStyle = (Style)FindResource("ColumnItem"), ItemTemplate = (DataTemplate)FindResource("ColumnRow"),
            SelectionMode = SelectionMode.Extended, Width = 250, ItemsSource = items.ToList(), Tag = folder,
            BorderBrush = (Brush)FindResource("SeparatorBrush"), BorderThickness = new Thickness(0, 0, 1, 0), Padding = new Thickness(0, 6, 0, 6),
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled); // sonst wird ein langer Name nie gekürzt
        list.SelectionChanged += Column_SelectionChanged;
        list.PreviewMouseRightButtonDown += View_RightButtonDown;
        list.PreviewMouseLeftButtonDown += Column_LeftDown;
        list.PreviewMouseLeftButtonUp += (_, e) => SelectPressedItem(list, e, ColumnScroller);
        list.MouseDoubleClick += (_, e) => { if (ItemFromEvent(e) is { } i) OpenItem(i); };
        ColumnHost.Children.Add(list);
    }

    private void Column_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ListBox list) return;
        int index = ColumnHost.Children.IndexOf(list);
        while (ColumnHost.Children.Count > index + 1) ColumnHost.Children.RemoveAt(ColumnHost.Children.Count - 1);
        if (list.SelectedItems.Count == 1 && list.SelectedItem is FileItem item)
        {
            if (item.IsFolder)
            {
                try { AddColumn(Sorted(Enumerate(item.Path, CancellationToken.None).Where(i => _showHidden || !i.IsHidden)), item.Path); }
                catch (Exception ex) { ColumnHost.Children.Add(new TextBlock { Text = ex is UnauthorizedAccessException ? "Kein Zugriff" : ex.Message, Margin = new Thickness(14), Style = (Style)FindResource("SecondaryText") }); }
            }
            else ColumnHost.Children.Add(BuildColumnPreview(item));
            Dispatcher.BeginInvoke(() => ColumnScroller.ScrollToRightEnd(), DispatcherPriority.Background);
        }
        UpdatePreview(list.SelectedItem as FileItem);
        UpdateStatus();
    }

    private FrameworkElement BuildColumnPreview(FileItem item)
    {
        var img = new Image { Width = 180, Height = 180, Margin = new Thickness(0, 10, 0, 10) };
        LoadLargeImage(item, img, 400);
        return new StackPanel
        {
            Width = 280, Margin = new Thickness(16),
            Children =
            {
                img,
                new TextBlock { Text = item.Name, Style = (Style)FindResource("HeadlineText"), TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Center },
                new TextBlock { Text = $"{item.Kind} – {item.SizeText}", Style = (Style)FindResource("CaptionText"), HorizontalAlignment = HorizontalAlignment.Center },
            },
        };
    }

    // ================= Auswahl & Vorschau =================

    private void OnSelectionChanged(ListBox view)
    {
        if (view != ActiveSelector()) return;
        var item = view.SelectedItem as FileItem;
        if (view == GalleryStrip && item is not null)
        {
            GalleryName.Text = item.Name;
            LoadLargeImage(item, GalleryImage, 1400);
            GalleryStrip.ScrollIntoView(item);
        }
        UpdatePreview(item);
        UpdateStatus();
    }

    private static readonly string[] TextExt = [".txt", ".md", ".log", ".json", ".xml", ".csv", ".cs", ".py", ".js", ".ts", ".ps1", ".ini", ".cfg", ".yaml", ".yml", ".html", ".css", ".bat"];

    private void LoadLargeImage(FileItem item, Image target, int width)
    {
        target.Source = item.Icon;
        if (item.IsFolder || !PictureExt.Contains(item.Extension.ToLowerInvariant())) return;
        _ = IconService.GetThumbnail(item.Path, width).ContinueWith(t => { if (t.Status == TaskStatus.RanToCompletion && t.Result is { } img) Dispatcher.BeginInvoke(() => target.Source = img); }, TaskScheduler.Default);
    }

    private void UpdatePreview(FileItem? item)
    {
        if (!_showPreview) return;
        PreviewPanel.Visibility = item is null ? Visibility.Hidden : Visibility.Visible;
        if (item is null) return;
        LoadLargeImage(item, PreviewImage, 600);
        PreviewName.Text = item.Name;
        PreviewKind.Text = Loc.T(item.IsFolder ? item.Kind : $"{item.Kind} – {item.SizeText}");
        PreviewInfo.Children.Clear();
        PreviewInfo.RowDefinitions.Clear();
        PreviewInfo.ColumnDefinitions.Clear();
        PreviewInfo.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
        PreviewInfo.ColumnDefinitions.Add(new ColumnDefinition());
        int row = 0;
        void Info(string label, string value)
        {
            PreviewInfo.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var l = new TextBlock { Text = label, Style = (Style)FindResource("CaptionText"), Margin = new Thickness(0, 2, 0, 2) };
            var v = new TextBlock { Text = value, Style = (Style)FindResource("CaptionText"), Foreground = (Brush)FindResource("LabelPrimaryBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2) };
            Grid.SetRow(l, row); Grid.SetRow(v, row); Grid.SetColumn(v, 1);
            PreviewInfo.Children.Add(l); PreviewInfo.Children.Add(v);
            row++;
        }
        if (item.IsRealFile)
        {
            Info("Erstellt", item.CreatedText);
            Info("Geändert", item.ModifiedText);
            if (!item.IsFolder) Info("Größe", $"{item.SizeText} ({item.Size:N0} Byte)");
            Info("Pfad", item.Path);
        }
        else if (item.IsDrive) Info("Speicher", item.DriveText);
        PreviewText.Visibility = Visibility.Collapsed;
        if (!item.IsFolder && item.IsRealFile && TextExt.Contains(item.Extension.ToLowerInvariant()) && item.Size < 50_000_000)
        {
            try
            {
                using var reader = new StreamReader(item.Path, detectEncodingFromByteOrderMarks: true);
                var buffer = new char[4000];
                PreviewText.Text = new string(buffer, 0, reader.Read(buffer, 0, buffer.Length));
                PreviewText.Visibility = Visibility.Visible;
            }
            catch (Exception) { }
        }
    }

    private void TogglePreview()
    {
        _showPreview = _lastPreview = !_showPreview;
        ShowPreviewPane();
        UpdatePreview(SelectedItems().FirstOrDefault());
    }

    // ================= Maus =================

    private static bool Within<T>(RoutedEventArgs e) where T : DependencyObject
    {
        for (var d = e.OriginalSource as DependencyObject; d is not null; d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is T) return true;
        return false;
    }

    private static FileItem? ItemFromEvent(RoutedEventArgs e)
    {
        for (var d = e.OriginalSource as DependencyObject; d is not null; d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
        {
            if (d is ListBoxItem { DataContext: FileItem fi }) return fi;
            if (d is ListBox) return null;
        }
        return null;
    }

    private void View_LeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not ListBox list || Within<TextBox>(e) || Within<ScrollBar>(e) || Within<GridViewColumnHeader>(e)) return;
        _dragStart = e.GetPosition(this);
        _collapseTo = null;
        _pressedItem = null;
        var item = ItemFromEvent(e);
        bool modifiers = Keyboard.Modifiers.HasFlag(ModifierKeys.Control) || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        _clickRename.Stop();
        _renameArmed = null;
        // Klick auf den Namen eines bereits allein markierten Eintrags merkt sich das Umbenennen vor
        _renameCandidate = item is not null && e.ClickCount == 1 && !modifiers && list.SelectedItems.Count == 1 && ReferenceEquals(list.SelectedItem, item)
            && e.OriginalSource is TextBlock tb && (tb.Text == item.Name || tb.Text == item.EditName) ? item : null;
        if (item is null)
        {
            _dragArmed = false;
            if (list == GalleryStrip) return;
            (list == IconView ? _iconMarquee : _listMarquee).Begin(e.GetPosition(list), modifiers ? list.SelectedItems.OfType<FileItem>() : []);
            list.Focus();
            e.Handled = true;
            return;
        }
        _dragArmed = list != GalleryStrip; // im Galerie-Streifen bedeutet Ziehen: wischen
        if (e.ClickCount >= 2) { OpenItem(item); e.Handled = true; return; }
        if (modifiers) return; // Strg/Shift macht die Liste selbst
        if (list == GalleryStrip) { _pressedItem = item; e.Handled = true; return; }
        if (list.SelectedItems.Contains(item)) { if (list.SelectedItems.Count > 1) _collapseTo = item; }
        else { list.SelectedItems.Clear(); list.SelectedItem = item; }
        (list.ItemContainerGenerator.ContainerFromItem(item) as UIElement)?.Focus();
        e.Handled = true;
    }

    private void View_LeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender == GalleryStrip) SelectPressedItem(GalleryStrip, e, null);
        if (sender is ListBox list && _collapseTo is { } item) { list.SelectedItems.Clear(); list.SelectedItem = item; }
        _collapseTo = null;
        // Nur wenn nicht gezogen wurde (Ziehen setzt _dragArmed zurück)
        if (_renameCandidate is { } rc && _dragArmed) { _renameArmed = rc; _clickRename.Start(); }
        _renameCandidate = null;
        _dragArmed = false;
    }

    private void View_MiddleDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Middle && ItemFromEvent(e) is { IsFolder: true } f) { NewTab(f.Path); e.Handled = true; }
    }

    private void View_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_dragArmed || e.LeftButton != MouseButtonState.Pressed) return;
        var pos = e.GetPosition(this);
        if (Math.Abs(pos.X - _dragStart.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(pos.Y - _dragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        _dragArmed = false;
        _collapseTo = null;
        var paths = SelectedFiles().ToArray();
        var apps = SelectedItems().Where(i => i.IsApp).ToList();
        if (paths.Length == 0 && apps.Count > 0)
        {
            // Programme lassen sich ins Dock ziehen
            var data = new DataObject(Shell.DockWindow.AppDragFormat, string.Join("\n", apps.Select(a => a.Path)));
            Shell.DragGhost.Run((DependencyObject)sender, data, DragDropEffects.Link | DragDropEffects.Copy,
                apps.Select(i => i.Icon).ToList(), apps.Count == 1 ? apps[0].Name : $"{apps.Count} Apps", apps.Count);
            return;
        }
        if (paths.Length == 0) return;
        var dragged = _items.Where(i => i.IsSelected).ToList();
        Shell.DragGhost.Run((DependencyObject)sender, Shell.DragGhost.FileData(paths), DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link,
            dragged.Select(i => i.Icon).ToList(), dragged.Count == 1 ? dragged[0].Name : $"{paths.Length} Objekte", paths.Length);
    }

    private void OpenItem(FileItem item)
    {
        if (item.IsApp) { ShellActions.Launch(item.Path); return; }
        if (item.IsFolder) { Navigate(item.Path); return; }
        if (item.Extension.Equals(".lnk", StringComparison.OrdinalIgnoreCase) && AppCatalog.ResolveShortcut(item.Path) is { } t && Directory.Exists(t)) { Navigate(t); return; }
        ShellActions.Launch(item.Path);
    }

    // ================= Menüs =================

    private void View_RightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not ListBox list || Within<TextBox>(e)) return;
        var item = ItemFromEvent(e);
        if (item is not null && !list.SelectedItems.Contains(item)) { list.SelectedItems.Clear(); list.SelectedItems.Add(item); }
        else if (item is null) list.UnselectAll();
        var menu = item is null ? BackgroundMenu() : ItemMenu(item);
        menu.PlacementTarget = list;
        menu.IsOpen = true;
        e.Handled = true;
    }

    private static MenuItem Mi(string header, Action action, string? gesture = null, bool enabled = true)
    {
        var mi = new MenuItem { Header = header, InputGestureText = gesture ?? "", IsEnabled = enabled };
        mi.Click += (_, _) => action();
        return mi;
    }

    private void NativeMenu(IReadOnlyList<string> paths)
    {
        Dispatcher.BeginInvoke(() => { if (Win.GetCursorPos(out var p)) ShellNative.ShowContextMenu(Handle, paths, p.X, p.Y); }, DispatcherPriority.Background);
    }

    private ContextMenu ItemMenu(FileItem clicked)
    {
        var sel = SelectedItems();
        var paths = sel.Where(i => i.IsRealFile).Select(i => i.Path).ToList();
        var m = new ContextMenu();
        m.Items.Add(Mi("Öffnen", () => { foreach (var i in sel) OpenItem(i); }, "Eingabe"));
        if (clicked.IsApp)
        {
            m.Items.Add(Mi("Im Dock behalten", () =>
            {
                App.Settings.Dock.Pinned ??= AppCatalog.DefaultPinned();
                if (!App.Settings.Dock.Pinned.Contains(clicked.Path)) App.Settings.Dock.Pinned.Add(clicked.Path);
                App.SaveSettings();
                Shell.ShellHost.Current?.RefreshDock();
            }));
            return m;
        }
        if (clicked.IsFolder)
        {
            m.Items.Add(Mi("In neuem Tab öffnen", () => NewTab(clicked.Path)));
            m.Items.Add(Mi("In neuem Fenster öffnen", () => OpenNew(clicked.Path)));
        }
        else m.Items.Add(Mi("Öffnen mit …", () => FileOps.OpenWith(clicked.Path)));
        m.Items.Add(new Separator());
        if (clicked.IsRealFile)
        {
            m.Items.Add(Mi("Ausschneiden", () => FileOps.CopyToClipboard(paths, cut: true), "Strg+X"));
            m.Items.Add(Mi("Kopieren", () => FileOps.CopyToClipboard(paths, cut: false), "Strg+C"));
            m.Items.Add(Mi("Als Pfad kopieren", CopyAsPath, "Strg+Shift+C"));
            m.Items.Add(Mi("Duplizieren", () => FileOps.Duplicate(paths), "Strg+D"));
            m.Items.Add(new Separator());
            m.Items.Add(Mi("Umbenennen", () => clicked.IsRenaming = true, "F2", sel.Count == 1));
            m.Items.Add(Mi("In den Papierkorb legen", () => Trash(paths), "Entf"));
            m.Items.Add(new Separator());
            if (!IsReal) m.Items.Add(Mi("Dateipfad öffnen", () => Reveal(clicked.Path)));
        }
        m.Items.Add(Mi("Eigenschaften", () => ShellActions.ShowProperties(clicked.Path), "Alt+Eingabe"));
        m.Items.Add(Mi("Weitere Optionen anzeigen", () => NativeMenu(sel.Select(i => i.Path).ToList()), "Umschalt+F10"));
        return m;
    }

    private ContextMenu BackgroundMenu()
    {
        var m = new ContextMenu();
        m.Items.Add(Mi("Neuer Ordner", NewFolder, "Strg+Shift+N", IsReal));
        var create = new MenuItem { Header = "Neues Dokument", IsEnabled = IsReal };
        foreach (var t in NewFileTemplates.Available())
            create.Items.Add(Mi(t.Name, () => NewFile(t)));
        if (create.Items.Count > 0) m.Items.Add(create);
        m.Items.Add(Mi("Einfügen", () => FileOps.Paste(_current), "Strg+V", IsReal && FileOps.ClipboardHasFiles()));
        m.Items.Add(Mi("Widerrufen", UndoLast, "Strg+Z", FileUndo.CanUndo));
        m.Items.Add(new Separator());
        m.Items.Add(Mi("Zum Windows Explorer wechseln", () => FileManagerSwitch.ToWindowsExplorer(this)));
        m.Items.Add(new Separator());
        var view = new MenuItem { Header = "Anzeigen" };
        foreach (var (mode, label, key) in new[] { ("Icons", "Symbole", "Strg+1"), ("List", "Liste", "Strg+2"), ("Columns", "Spalten", "Strg+3"), ("Gallery", "Galerie", "Strg+4") })
        {
            var mi = Mi(label, () => SetView(mode), key);
            mi.IsCheckable = true; mi.IsChecked = _viewMode == mode;
            view.Items.Add(mi);
        }
        m.Items.Add(view);
        var sort = new MenuItem { Header = "Sortieren nach" };
        foreach (var (key, label) in new[] { ("Name", "Name"), ("Added", "Zuletzt hinzugefügt / heruntergeladen"), ("Date", "Änderungsdatum"), ("Kind", "Typ"), ("Size", "Größe") })
        {
            var mi = Mi(label, () => { _sortKey = key; _sortDesc = key is "Date" or "Size" or "Added"; _autoSort = false; ApplyView(); });
            mi.IsCheckable = true; mi.IsChecked = _sortKey == key;
            sort.Items.Add(mi);
        }
        m.Items.Add(sort);
        var hidden = Mi("Ausgeblendete Elemente", ToggleHidden, "Strg+Shift+.");
        hidden.IsCheckable = true; hidden.IsChecked = _showHidden;
        m.Items.Add(hidden);
        var preview = Mi("Vorschaubereich", TogglePreview, "Strg+Shift+P");
        preview.IsCheckable = true; preview.IsChecked = _showPreview;
        m.Items.Add(preview);
        m.Items.Add(new Separator());
        m.Items.Add(Mi("Terminal hier öffnen", OpenTerminal, null, IsReal));
        m.Items.Add(Mi("Eigenschaften", () => ShellActions.ShowProperties(_current), "Alt+Eingabe", IsReal));
        m.Items.Add(Mi("Weitere Optionen anzeigen", () => NativeMenu([_current]), null, IsReal));
        return m;
    }

    private void SwitchToExplorer_Click(object sender, RoutedEventArgs e) => FileManagerSwitch.ToWindowsExplorer(this);

    private void More_Click(object sender, RoutedEventArgs e)
    {
        var m = BackgroundMenu();
        m.PlacementTarget = (UIElement)sender;
        m.Placement = PlacementMode.Bottom;
        m.IsOpen = true;
    }

    private void OpenTerminal()
    {
        try { Process.Start(new ProcessStartInfo("wt.exe", $"-d \"{_current}\"") { UseShellExecute = true })?.Dispose(); }
        catch (Exception) { Process.Start(new ProcessStartInfo("powershell.exe") { WorkingDirectory = _current, UseShellExecute = true })?.Dispose(); }
    }

    // ================= Aktionen =================

    private void NewFolder_Click(object sender, RoutedEventArgs e) => NewFolder();
    private void Cut_Click(object sender, RoutedEventArgs e) => FileOps.CopyToClipboard(SelectedFiles(), cut: true);
    private void Copy_Click(object sender, RoutedEventArgs e) => FileOps.CopyToClipboard(SelectedFiles(), cut: false);
    private void Paste_Click(object sender, RoutedEventArgs e) { if (IsReal) FileOps.Paste(_current); }
    private void Rename_Click(object sender, RoutedEventArgs e) => StartRename();
    private void Delete_Click(object sender, RoutedEventArgs e) => Trash(SelectedFiles());

    private void StartRename()
    {
        var sel = SelectedItems();
        if (sel.Count == 1 && sel[0].IsRealFile) sel[0].IsRenaming = true;
    }

    private void CopyAsPath()
    {
        var paths = SelectedFiles();
        if (paths.Count == 0 && IsReal) paths.Add(_current);
        if (paths.Count > 0) Clipboard.SetText(string.Join(Environment.NewLine, paths.Select(p => $"\"{p}\"")));
    }

    private void NewFile(NewFileTemplates.Template t)
    {
        if (!IsReal) return;
        var created = NewFileTemplates.Create(_current, t);
        if (created is null) return;
        _pendingSelect = created;
        _renameAfterLoad = created;
        Load(keepSelection: false);
    }

    private void NewFolder()
    {
        if (!IsReal) return;
        var created = FileOps.NewFolder(_current);
        if (created is null) return;
        _pendingSelect = created;
        _renameAfterLoad = created;
        Load(keepSelection: false);
    }

    private void Trash(IReadOnlyList<string> paths)
    {
        if (paths.Count > 0 && FileOps.MoveToTrash(paths, this)) Load(keepSelection: false);
    }

    private void Info_Click(object sender, RoutedEventArgs e)
    {
        var p = SelectedItems().FirstOrDefault(i => !i.IsApp)?.Path ?? (IsReal ? _current : null);
        if (p is not null) ShellActions.ShowProperties(p);
    }

    private void UndoLast() { if (FileUndo.CanUndo) { FileUndo.Undo(); Load(keepSelection: true); } }

    private void ToggleHidden() { _showHidden = _lastHidden = !_showHidden; ApplyView(SelectedPaths().ToList()); }

    // ================= Suche =================

    private void Search_TextChanged(object sender, TextChangedEventArgs e)
    {
        _searchCts?.Cancel();
        _searchDelay.Stop();
        if (_current == SearchResults && SearchBox.Text.Trim().Length == 0)
        {
            Navigate(_tab.SearchBase ?? Home, addHistory: false);
            return;
        }
        ApplyView();
        if (SearchBox.Text.Trim().Length >= 2 && _current != Apps && _current != Network) _searchDelay.Start();
    }

    private void Search_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { ClearSearch(); ApplyView(); e.Handled = true; }
        else if (e.Key == Key.Enter) { _searchDelay.Stop(); StartDeepSearch(); e.Handled = true; }
    }

    private void ClearSearch()
    {
        _searchCts?.Cancel();
        _searchDelay.Stop();
        if (SearchBox.Text.Length > 0 && _current != SearchResults) { SearchBox.TextChanged -= Search_TextChanged; SearchBox.Text = string.Empty; SearchBox.TextChanged += Search_TextChanged; }
        LocationColumn.Width = _current == SearchResults ? 240 : 0;
        FillNameColumn();
    }

    private async void StartDeepSearch()
    {
        var term = SearchBox.Text.Trim();
        var root = _current == SearchResults ? _tab.SearchBase : _current;
        // Auf Start, Galerie und „Dieser PC“ im ganzen Benutzerordner suchen
        if (root is Home or Gallery or ThisPc) root = Sf(Environment.SpecialFolder.UserProfile);
        if (term.Length < 2 || root is null || root.StartsWith("::")) return;
        _searchCts?.Cancel();
        var cts = _searchCts = new CancellationTokenSource();
        _tab.SearchBase = root;
        StatusText.Text = Loc.T($"Suche „{term}“ …");
        var results = new List<FileItem>();
        try
        {
            await Task.Run(() =>
            {
                var opts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 14, AttributesToSkip = _showHidden ? 0 : FileAttributes.Hidden | FileAttributes.System };
                foreach (var info in new DirectoryInfo(root).EnumerateFileSystemInfos("*" + term + "*", opts))
                {
                    cts.Token.ThrowIfCancellationRequested();
                    if (FileItem.From(info, Path.GetDirectoryName(info.FullName)) is { } fi) results.Add(fi);
                    if (results.Count >= 1500) break;
                }
            }, cts.Token);
        }
        catch (OperationCanceledException) { return; }
        if (cts.IsCancellationRequested) return;
        if (_current != SearchResults) { _tab.Back.Push(_current); _tab.Forward.Clear(); }
        _tab.Location = SearchResults;
        _items = results;
        _watcher?.Dispose();
        _watcher = null;
        BuildTabs();
        BuildPathBar();
        LocationColumn.Width = 240;
        FillNameColumn();
        ApplyView();
        StatusText.Text = $"{results.Count} Treffer" + (results.Count >= 1500 ? " (gekürzt)" : "");
    }

    // ================= Tastatur =================

    private void OnKey(object sender, KeyEventArgs e)
    {
        var mods = Keyboard.Modifiers;
        bool ctrl = mods.HasFlag(ModifierKeys.Control), shift = mods.HasFlag(ModifierKeys.Shift), alt = mods.HasFlag(ModifierKeys.Alt);
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        bool inText = Keyboard.FocusedElement is TextBox;
        var sel = SelectedItems();
        var files = SelectedFiles();

        if (ctrl && key == Key.F || key == Key.F3) { SearchBox.Focus(); SearchBox.SelectAll(); }
        else if (ctrl && key == Key.L || alt && key == Key.D) BeginAddressEdit();
        else if (ctrl && key == Key.T) NewTab(Home);
        else if (ctrl && key == Key.W) CloseTab(_tab);
        else if (ctrl && key == Key.Tab && _tabs.Count > 1) SwitchTab(_tabs[(_tabs.IndexOf(_tab) + (shift ? _tabs.Count - 1 : 1)) % _tabs.Count]);
        else if (ctrl && shift && key == Key.N) NewFolder();
        else if (ctrl && key == Key.N) OpenNew(IsReal ? _current : null);
        else if (ctrl && key is Key.D1 or Key.NumPad1) SetView("Icons");
        else if (ctrl && key is Key.D2 or Key.NumPad2) SetView("List");
        else if (ctrl && key is Key.D3 or Key.NumPad3) SetView("Columns");
        else if (ctrl && key is Key.D4 or Key.NumPad4) SetView("Gallery");
        else if (ctrl && shift && key == Key.OemPeriod) ToggleHidden();
        else if (ctrl && shift && key == Key.P) TogglePreview();
        else if (alt && key == Key.Left) GoBack();
        else if (alt && key == Key.Right) GoForward();
        else if (alt && key == Key.Up) GoUp();
        else if (alt && key == Key.Enter) Info_Click(this, e);
        else if (key == Key.F5) { BuildSidebar(); Load(true); }
        else if (inText) return;
        else if (key == Key.Back) GoBack();
        else if (key == Key.Enter && sel.Count > 0) foreach (var i in sel) OpenItem(i);
        else if (key == Key.F2) StartRename();
        else if (key == Key.Delete && files.Count > 0) Trash(files);
        else if (ctrl && shift && key == Key.C) CopyAsPath();
        else if (ctrl && key == Key.C && files.Count > 0) FileOps.CopyToClipboard(files, cut: false);
        else if (ctrl && key == Key.X && files.Count > 0) FileOps.CopyToClipboard(files, cut: true);
        else if (ctrl && key == Key.V && IsReal) FileOps.Paste(_current);
        else if (ctrl && !shift && key == Key.Z) UndoLast();
        else if (ctrl && key == Key.D && files.Count > 0) FileOps.Duplicate(files);
        else if (ctrl && key == Key.A && ActiveSelector() is ListBox lb) lb.SelectAll();
        else if (key == Key.Space && sel.Count == 1 && sel[0].IsRealFile)
        {
            // Quick Look: Vorschau, Leertaste schließt wieder
            var list = _shown.Where(i => i.IsRealFile).Select(i => i.Path).ToList();
            Windows.QuickLookWindow.Toggle(list, Math.Max(0, list.IndexOf(sel[0].Path)), this);
        }
        else return;
        e.Handled = true;
    }

    // ================= Ziehen & Ablegen =================

    private string? DropTarget(DragEventArgs e)
    {
        // Seitenleiste: auf „Downloads“, „Schreibtisch“ usw. ablegen
        for (var d = e.OriginalSource as DependencyObject; d is not null; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
        {
            if (d is ListBoxItem { Tag: string t } && ReferenceEquals(ItemsControl.ItemsControlFromItemContainer((ListBoxItem)d), Sidebar))
                return Directory.Exists(t) ? t : null;
            if (d == Sidebar) return null;
        }
        return ItemFromEvent(e) is { IsFolder: true } folder ? folder.Path : IsReal ? _current : null;
    }

    /// <summary>Programm unter der Maus: Dateien darauf werden damit geöffnet.</summary>
    private static FileItem? ProgramUnder(DragEventArgs e) =>
        ItemFromEvent(e) is { IsFolder: false, IsRealFile: true } i && e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files
        && !files.Contains(i.Path, StringComparer.OrdinalIgnoreCase) && ShellActions.IsProgram(i.Path) ? i : null;

    private void OnDragOver(object sender, DragEventArgs e)
    {
        var program = ProgramUnder(e);
        Shell.DropHighlight.Over(e.OriginalSource, program ?? (ItemFromEvent(e) is { IsFolder: true } f ? f : null));
        if (program is not null) { e.Effects = DragDropEffects.Copy; e.Handled = true; return; }
        var target = DropTarget(e);
        e.Effects = target is null || !e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.None : MoveOrCopy((string[])e.Data.GetData(DataFormats.FileDrop), target, e.KeyStates);
        e.Handled = true;
    }

    private static DragDropEffects MoveOrCopy(string[] files, string target, DragDropKeyStates keys)
    {
        if (keys.HasFlag(DragDropKeyStates.ControlKey)) return DragDropEffects.Copy;
        if (keys.HasFlag(DragDropKeyStates.ShiftKey)) return DragDropEffects.Move;
        return files.Length > 0 && string.Equals(Path.GetPathRoot(files[0]), Path.GetPathRoot(target), StringComparison.OrdinalIgnoreCase) ? DragDropEffects.Move : DragDropEffects.Copy;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        Shell.DropHighlight.Clear();
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
        e.Handled = true;
        if (ProgramUnder(e) is { } program) { e.Effects = DragDropEffects.Copy; ShellActions.OpenFilesWith(program.Path, files); return; }
        var target = DropTarget(e);
        if (target is null) { e.Effects = DragDropEffects.None; return; }
        // GlassDesk verschiebt selbst. „Verschoben“ zu melden würde der Quelle erlauben, das Original zu löschen – auch nach einem Abbruch.
        e.Effects = DragDropEffects.Copy;
        files = files.Where(f => !Same(f, target)).ToArray();
        if (files.Length == 0) return;
        FileOps.Transfer(files, target, MoveOrCopy(files, target, e.KeyStates) == DragDropEffects.Move);
    }
}
