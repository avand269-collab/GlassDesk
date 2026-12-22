using System.Collections.ObjectModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using GlassDesk.App.Finder;
using GlassDesk.App.Services;
using GlassDesk.App.Widgets;
using GlassDesk.Core;
using GlassDesk.Design.Theming;
using GlassDesk.Interop;

namespace GlassDesk.App.Shell;

/// <summary>
/// Schreibtisch eines Monitors. Symbole liegen auf dem Hauptmonitor und erscheinen nur dann
/// auf einem anderen Monitor, wenn man sie dorthin zieht.
/// </summary>
public partial class DesktopWindow : ShellWindow
{
    private const int WM_WINDOWPOSCHANGING = 0x0046;
    /// <summary>Gerade werden Symbole vom Schreibtisch gezogen (gilt für alle Monitore).</summary>
    private static bool _draggingDesktopItems;
    public const string WidgetDragFormat = "GlassDeskWidget";
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string name);
    private static readonly uint WM_TASKBARCREATED = RegisterWindowMessage("TaskbarCreated");

    private readonly bool _isPrimary;
    private readonly ObservableCollection<FileItem> _items = new();
    private readonly List<FileSystemWatcher> _watchers = new();
    private readonly DispatcherTimer _reloadDebounce = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly DispatcherTimer _saveDebounce = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly MarqueeSelector _marquee;
    private string _sortBy = "Name";
    private Point _dragStart;
    private bool _dragArmed, _asleep, _editingWidgets;

    public event Action? TaskbarCreated;

    public static string UserDesktop => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    public static string PublicDesktop => Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
    public bool IsPrimaryDesktop => _isPrimary;
    /// <summary>Hintergrund kommt von Wallpaper Engine (fest beim Erstellen des Fensters).</summary>
    public bool Transparent { get; }
    private static DesktopSettings S => App.Settings.Desktop;

    public DesktopWindow(MonitorInfo monitor, bool isPrimary, double topInset, double bottomInset) : base(monitor)
    {
        _isPrimary = isPrimary;
        ApplyLayout();
        InitializeComponent();
        // Wallpaper Engine: Fenster durchsichtig, damit der bewegte Hintergrund durchscheint.
        // Fast unsichtbares Schwarz statt ganz durchsichtig – sonst gingen Klicks auf den Schreibtisch ins Leere.
        Transparent = WallpaperEngine.Active;
        if (Transparent)
        {
            AllowsTransparency = true;
            Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
        }
        Icons.ItemsSource = _items;
        Icons.Margin = new Thickness(0, topInset + 8, 14, bottomInset + 8);
        WidgetHost.Margin = new Thickness(22, topInset + 14, 22, bottomInset + 8);
        _marquee = new MarqueeSelector(Root,
            () => _items.Select(i => (Icons.ItemContainerGenerator.ContainerFromItem(i) as FrameworkElement, i)).Where(p => p.Item1 is not null).Select(p => (p.Item1!, p.i)),
            selected => { var set = selected.ToHashSet(); foreach (var i in _items) i.IsSelected = set.Contains(i); });
        _reloadDebounce.Tick += (_, _) => { _reloadDebounce.Stop(); ShellHost.Current?.RefreshDesktopIcons(); };
        _saveDebounce.Tick += (_, _) => { _saveDebounce.Stop(); App.SaveSettings(); };
        DragOver += OnDragOver;
        Drop += OnDrop;
        PreviewMouseWheel += OnWheel;
        FileItem.Renamed += ReloadIcons;
        SpotlightWindow.OpenChanged += OnSpotlightChanged;

        Loaded += (_, _) =>
        {
            ApplyWallpaper();
            if (_isPrimary && App.Settings.Features.DesktopSearchBar) BuildSearchBar();
            ApplyOptions();
        };
        Closed += (_, _) =>
        {
            FileItem.Renamed -= ReloadIcons;
            SpotlightWindow.OpenChanged -= OnSpotlightChanged;
            foreach (var w in _watchers) w.Dispose();
            _watchers.Clear();
        };
    }

    /// <summary>Übernimmt "Symbole/Widgets anzeigen" sofort.</summary>
    public void ApplyOptions()
    {
        if (_asleep) return;
        Icons.Visibility = S.ShowIcons ? Visibility.Visible : Visibility.Collapsed;
        WidgetHost.Visibility = S.ShowWidgets ? Visibility.Visible : Visibility.Collapsed;
        if (S.ShowWidgets && _isPrimary && WidgetHost.Children.Count == 0) BuildWidgets();
        if (!S.ShowWidgets) WidgetHost.Children.Clear();
        if (S.ShowIcons) { ReloadIcons(); if (_isPrimary && _watchers.Count == 0) StartWatching(); }
        else _items.Clear();
    }

    /// <summary>Im Vollbild ist der Schreibtisch verdeckt: Widgets und Symbole brauchen dann keinen Speicher.</summary>
    public void SetAsleep(bool asleep)
    {
        if (_asleep == asleep) return;
        _asleep = asleep;
        if (asleep) { WidgetHost.Children.Clear(); _items.Clear(); }
        else ApplyOptions();
    }

    /// <summary>Symbolgröße, Abstand und Schrift wie in den Darstellungsoptionen von macOS.</summary>
    public void ApplyLayout()
    {
        double icon = Math.Clamp(S.IconSize, 16, 128), text = Math.Clamp(S.TextSize, 10, 16), gap = Math.Clamp(S.GridSpacing, 0, 60);
        bool right = S.LabelPosition == "Right";
        double line = Math.Ceiling(text * 1.34), cellW, cellH, labelW;
        if (right)
        {
            labelW = Math.Max(92, text * 10);
            cellW = icon + labelW + 22 + gap;
            cellH = Math.Max(icon + 10, line * 2 + 8) + gap * 0.4;
        }
        else
        {
            cellW = Math.Max(icon + 22, 68) + gap;
            cellH = icon + 12 + line * 2 + 6 + gap * 0.4;
            labelW = cellW - 10;
        }
        Resources["DeskCellW"] = cellW;
        Resources["DeskCellH"] = cellH;
        Resources["DeskIcon"] = icon;
        Resources["DeskText"] = text;
        Resources["DeskLabelW"] = labelW;
        Resources["DeskLabelH"] = line * 2 + 1;
        Resources["DeskOrient"] = right ? Orientation.Horizontal : Orientation.Vertical;
        Resources["DeskTextAlign"] = right ? TextAlignment.Left : TextAlignment.Center;
        Resources["DeskLabelAlign"] = right ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        Resources["DeskLabelMargin"] = right ? new Thickness(3, 3, 0, 0) : new Thickness(0, 2, 0, 0);
    }

    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) return;
        S.IconSize = Math.Clamp(Math.Round((S.IconSize + (e.Delta > 0 ? 6 : -6)) / 2) * 2, 16, 128); // Strg+Mausrad wie in Windows
        ShellHost.Current?.ApplyDesktopLayout();
        _saveDebounce.Stop();
        _saveDebounce.Start();
        e.Handled = true;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Place(Monitor.Bounds, Win.HWND_BOTTOM);
    }

    protected override nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == WM_WINDOWPOSCHANGING)
        {
            var pos = Marshal.PtrToStructure<Win.WINDOWPOS>(lParam);
            if ((pos.flags & Win.SWP_NOZORDER) == 0)
            {
                pos.hwndInsertAfter = Win.HWND_BOTTOM;
                Marshal.StructureToPtr(pos, lParam, false);
            }
        }
        else if (msg == WM_TASKBARCREATED) TaskbarCreated?.Invoke();
        return 0;
    }

    public void ApplyWallpaper()
    {
        var images = WallpaperService.Get(Monitor.Width, Monitor.Height);
        Wallpaper.Source = images.Sharp;
        Wallpaper.Opacity = Transparent ? 0 : 1; // bleibt als Fläche für die Glaseffekte erhalten
        foreach (var panel in Panels(WidgetHost).Concat(Panels(SearchBarHost))) panel.BackdropImage = images.Glass;
    }

    private static IEnumerable<Design.Controls.GlassPanel> Panels(Panel host)
    {
        foreach (var child in host.Children)
        {
            if (child is WidgetFrame f) yield return f.Widget;
            else if (child is Design.Controls.GlassPanel g) yield return g;
            else if (child is Panel p) foreach (var inner in Panels(p)) yield return inner;
        }
    }

    // ---------------- Widgets ----------------

    private void BuildWidgets()
    {
        WidgetHost.Children.Clear();
        S.Widgets ??= WidgetCatalog.DefaultLayout();
        foreach (var placement in S.Widgets.ToList()) AddFrame(placement);
    }

    private WidgetFrame? AddFrame(WidgetPlacement placement)
    {
        if (WidgetCatalog.Find(placement.Kind) is not { } kind) return null;
        var widget = kind.Create();
        widget.BackdropArea = Wallpaper;
        widget.BackdropImage = WallpaperService.Get(Monitor.Width, Monitor.Height).Glass;
        var frame = new WidgetFrame(placement, widget);
        frame.RemoveRequested += RemoveWidget;
        frame.Moved += App.SaveSettings;
        frame.MenuRequested += (f, _) =>
        {
            var m = new ContextMenu { PlacementTarget = f };
            m.Items.Add(Item("Widget entfernen", () => RemoveWidget(f)));
            m.Items.Add(Item("Widgets bearbeiten …", EditWidgets));
            m.IsOpen = true;
        };
        frame.SetEditing(_editingWidgets);
        WidgetHost.Children.Add(frame);
        return frame;
    }

    public IEnumerable<WidgetFrame> WidgetFrames => WidgetHost.Children.OfType<WidgetFrame>();

    private void RemoveWidget(WidgetFrame frame)
    {
        WidgetHost.Children.Remove(frame);
        S.Widgets?.Remove(frame.Placement);
        App.SaveSettings();
    }

    /// <summary>Legt ein Widget ab: an der Mausposition oder am ersten freien Platz.</summary>
    public void AddWidget(string kindId, Point? at = null)
    {
        if (WidgetCatalog.Find(kindId) is not { } kind) return;
        if (!S.ShowWidgets) { S.ShowWidgets = true; ApplyOptions(); }
        S.Widgets ??= WidgetCatalog.DefaultLayout();
        var placement = new WidgetPlacement { Kind = kind.Id };
        S.Widgets.Add(placement);
        var frame = AddFrame(placement);
        if (frame is null) return;
        WidgetHost.UpdateLayout();
        var spot = at is { } p ? new Point(Math.Max(0, p.X - frame.ActualWidth / 2), Math.Max(0, p.Y - frame.ActualHeight / 2)) : FreeSpot(frame);
        placement.X = Math.Round(spot.X / 8) * 8;
        placement.Y = Math.Round(spot.Y / 8) * 8;
        Canvas.SetLeft(frame, placement.X);
        Canvas.SetTop(frame, placement.Y);
        App.SaveSettings();
    }

    private Point FreeSpot(WidgetFrame frame)
    {
        double w = frame.ActualWidth + 14, h = frame.ActualHeight + 14, maxX = WidgetHost.ActualWidth * 0.62, maxY = WidgetHost.ActualHeight - h;
        var taken = WidgetFrames.Where(f => f != frame).Select(f => new Rect(f.Placement.X, f.Placement.Y, f.ActualWidth + 14, f.ActualHeight + 14)).ToList();
        for (double x = 0; x <= maxX; x += 16)
            for (double y = 0; y <= maxY; y += 16)
            {
                var r = new Rect(x, y, w, h);
                if (!taken.Any(t => t.IntersectsWith(r))) return new Point(x, y);
            }
        return new Point(0, 0);
    }

    public void SetWidgetEditing(bool editing)
    {
        _editingWidgets = editing;
        foreach (var f in WidgetFrames) f.SetEditing(editing);
        if (!editing) App.SaveSettings();
    }

    private void EditWidgets() => WidgetGalleryWindow.ShowFor(this);

    // ---------------- Spotlight-Lupe ----------------

    /// <summary>Die Lupe und daneben die Filterknöpfe – genau dort, wo sich Spotlight aufzieht.</summary>
    private void BuildSearchBar()
    {
        SearchBarHost.Children.Clear();
        SearchBarHost.Margin = new Thickness(0, Monitor.Height / Monitor.DpiScale * 0.2 + 10, 0, 0);
        var glass = WallpaperService.Get(Monitor.Width, Monitor.Height).Glass;
        Design.Controls.GlassPanel Circle(string glyph, double size, double left, string tip, Action click)
        {
            var p = new Design.Controls.GlassPanel
            {
                Width = 52, Height = 52, CornerRadius = new CornerRadius(26), Margin = new Thickness(left, 0, 0, 0), BackdropArea = Wallpaper, BackdropImage = glass, Cursor = Cursors.Hand, ToolTip = tip,
                Content = new TextBlock { Text = glyph, FontFamily = (FontFamily)FindResource("SymbolFont"), FontSize = size, Opacity = 0.9, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
            p.SetResourceReference(BackgroundProperty, "GlassTintBrush");
            p.MouseLeftButtonDown += (_, e) => e.Handled = true;
            p.MouseLeftButtonUp += (_, e) => { e.Handled = true; click(); };
            return p;
        }
        SearchBarHost.Children.Add(Circle("\uE721", 19, 0, "Spotlight-Suche", () => SpotlightWindow.Open(null)));
        foreach (var (glyph, kind, tip) in new[] { ("\uE71D", ResultKind.App, "Programme"), ("\uE8B7", ResultKind.File, "Dateien"), ("\uE945", ResultKind.Action, "Aktionen & Einstellungen"), ("\uE77F", ResultKind.Clipboard, "Zwischenablage") })
        {
            var k = kind;
            SearchBarHost.Children.Add(Circle(glyph, 17, 10, tip, () => SpotlightWindow.Open(k)));
        }
    }

    /// <summary>Solange Spotlight offen ist, liegt es genau hier – die Schreibtisch-Knöpfe treten zurück.</summary>
    private void OnSpotlightChanged(bool open) => SearchBarHost.Opacity = open ? 0 : 1;

    // ---------------- Symbole ----------------

    private void StartWatching()
    {
        foreach (var dir in new[] { UserDesktop, PublicDesktop }.Where(Directory.Exists).Distinct())
        {
            try
            {
                var w = new FileSystemWatcher(dir) { EnableRaisingEvents = true };
                void Changed() => Dispatcher.BeginInvoke(() => { _reloadDebounce.Stop(); _reloadDebounce.Start(); });
                w.Created += (_, _) => Changed();
                w.Deleted += (_, _) => Changed();
                w.Renamed += (_, _) => Changed();
                _watchers.Add(w);
            }
            catch (Exception ex) { Log.Warn($"Desktop-Ordner wird nicht überwacht: {dir}", ex); }
        }
    }

    private bool BelongsHere(string path)
    {
        var map = S.IconMonitors;
        if (map.TryGetValue(path, out var device) && Monitors.All().Any(m => m.DeviceName == device)) return device == Monitor.DeviceName;
        return _isPrimary;
    }

    public void ReloadIcons()
    {
        if (!S.ShowIcons || _asleep) return;
        var selected = _items.Where(i => i.IsSelected).Select(i => i.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var hidden = S.HiddenItems.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var list = new List<FileItem>();
        foreach (var dir in new[] { UserDesktop, PublicDesktop }.Where(Directory.Exists).Distinct())
        {
            try
            {
                foreach (var entry in new DirectoryInfo(dir).EnumerateFileSystemInfos())
                {
                    if ((entry.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0 || hidden.Contains(entry.FullName) || !BelongsHere(entry.FullName)) continue;
                    if (FileItem.From(entry) is { } item) { item.IsSelected = selected.Contains(item.Path); list.Add(item); }
                }
            }
            catch (Exception ex) { Log.Warn($"Desktop-Ordner nicht lesbar: {dir}", ex); }
        }
        if (_isPrimary)
            foreach (var app in S.AddedApps)
            {
                var entry = app;
                list.Add(new FileItem
                {
                    Path = app.Target, Name = app.Name, Type = FileItemType.App, IsSelected = selected.Contains(app.Target),
                    RenameHandler = text => { entry.Name = text; App.SaveSettings(); ShellHost.Current?.RefreshDesktopIcons(); },
                });
            }
        IEnumerable<FileItem> sorted = _sortBy switch
        {
            "Kind" => list.OrderByDescending(i => i.IsFolder).ThenBy(i => i.Extension).ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase),
            "Date" => list.OrderByDescending(i => i.Modified),
            "Size" => list.OrderByDescending(i => i.Size),
            _ => list.OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase),
        };
        _items.Clear();
        foreach (var item in sorted) _items.Add(item);
    }

    private List<FileItem> Selection => _items.Where(i => i.IsSelected).ToList();
    private List<string> SelectionPaths => Selection.Where(i => i.IsRealFile).Select(i => i.Path).ToList();

    private static void RemoveFromDesktop(IEnumerable<FileItem> items)
    {
        foreach (var item in items)
        {
            if (item.IsRealFile) { if (!S.HiddenItems.Contains(item.Path, StringComparer.OrdinalIgnoreCase)) S.HiddenItems.Add(item.Path); }
            else S.AddedApps.RemoveAll(a => string.Equals(a.Target, item.Path, StringComparison.OrdinalIgnoreCase));
        }
        App.SaveSettings();
        ShellHost.Current?.RefreshDesktopIcons();
    }

    private void Background_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.Handled) return;
        Activate();
        Root.Focus();
        _marquee.Begin(e.GetPosition(Root), Keyboard.Modifiers.HasFlag(ModifierKeys.Control) ? Selection : []);
    }

    /// <summary>Liegt der Klick auf dem Namen (und nicht auf dem Symbol)?</summary>
    private static bool OnLabel(object? source)
    {
        for (var d = source as DependencyObject; d is Visual; d = VisualTreeHelper.GetParent(d))
            if (d is FrameworkElement { Name: "LabelBg" }) return true;
        return false;
    }

    private void Item_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: FileItem item } || e.OriginalSource is TextBox) return;
        e.Handled = true;
        Activate();
        Root.Focus();
        if (e.ClickCount >= 2)
        {
            _dragArmed = false;
            if (OnLabel(e.OriginalSource))
            {
                foreach (var i in _items) i.IsSelected = false;
                item.IsSelected = true;
                item.IsRenaming = true;
            }
            else ShellActions.OpenFile(item.Path);
            return;
        }
        _dragStart = e.GetPosition(this);
        _dragArmed = true;
        bool multi = Keyboard.Modifiers.HasFlag(ModifierKeys.Control) || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        if (multi) item.IsSelected = !item.IsSelected;
        else if (!item.IsSelected) { foreach (var i in _items) i.IsSelected = false; item.IsSelected = true; }
    }

    private void Item_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_dragArmed || e.LeftButton != MouseButtonState.Pressed) { _dragArmed = false; return; }
        var p = e.GetPosition(this);
        if (Math.Abs(p.X - _dragStart.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(p.Y - _dragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        _dragArmed = false;
        var paths = SelectionPaths.ToArray();
        if (paths.Length == 0) return;
        var sel = Selection;
        _draggingDesktopItems = true;
        try
        {
            DragGhost.Run((DependencyObject)sender, DragGhost.FileData(paths), DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link,
                sel.Select(i => i.Icon).ToList(), sel.Count == 1 ? sel[0].Name : $"{sel.Count} Objekte", sel.Count);
        }
        finally { _draggingDesktopItems = false; }
    }

    /// <summary>Programm-Symbol unter der Maus: Dateien darauf werden damit geöffnet, nicht verschoben.</summary>
    private static FileItem? ProgramUnder(DragEventArgs e, string[]? files)
    {
        for (var d = e.OriginalSource as DependencyObject; d is not null; d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is FrameworkElement { DataContext: FileItem { IsFolder: false, IsRealFile: true } i })
                return files is { Length: > 0 } && !files.Contains(i.Path, StringComparer.OrdinalIgnoreCase) && ShellActions.IsProgram(i.Path) ? i : null;
        return null;
    }

    /// <summary>Ordner-Symbol unter der Maus, falls die gezogenen Dateien hineingelegt werden sollen.</summary>
    private static FileItem? FolderUnder(DragEventArgs e, string[]? files)
    {
        for (var d = e.OriginalSource as DependencyObject; d is not null; d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is FrameworkElement { DataContext: FileItem { IsFolder: true } f })
                return files is not null && files.Any(x => string.Equals(x.TrimEnd('\\'), f.Path.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) ? null : f;
        return null;
    }

    private static bool SameDrive(string a, string b) => string.Equals(Path.GetPathRoot(a), Path.GetPathRoot(b), StringComparison.OrdinalIgnoreCase);

    private void OnDragOver(object sender, DragEventArgs e)
    {
        var files = e.Data.GetData(DataFormats.FileDrop) as string[];
        DropHighlight.Over(e.OriginalSource, FolderUnder(e, files) ?? ProgramUnder(e, files));
        if (e.Data.GetDataPresent(WidgetDragFormat)) e.Effects = DragDropEffects.Copy;
        else if (files is null || files.Length == 0) e.Effects = DragDropEffects.None;
        else if (FolderUnder(e, files) is { } folder)
            e.Effects = e.KeyStates.HasFlag(DragDropKeyStates.ControlKey) || !SameDrive(files[0], folder.Path) ? DragDropEffects.Copy : DragDropEffects.Move;
        else if (ProgramUnder(e, files) is not null) e.Effects = DragDropEffects.Copy;
        else e.Effects = _draggingDesktopItems ? DragDropEffects.Move : DragDropEffects.Move | DragDropEffects.Copy;
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(WidgetDragFormat) is string widget)
        {
            e.Handled = true;
            if (_isPrimary) AddWidget(widget, e.GetPosition(WidgetHost));
            return;
        }
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
        e.Handled = true;
        DropHighlight.Clear();
        // GlassDesk verschiebt selbst. „Verschoben“ zu melden würde der Quelle erlauben, das Original zu löschen – auch nach einem Abbruch.
        e.Effects = DragDropEffects.Copy;
        if (ProgramUnder(e, files) is { } program) { ShellActions.OpenFilesWith(program.Path, files); return; }
        if (FolderUnder(e, files) is { } folder)
        {
            // Auf einen Ordner gezogen: wirklich hineinlegen
            bool move = SameDrive(files[0], folder.Path) && !e.KeyStates.HasFlag(DragDropKeyStates.ControlKey);
            FileOps.Transfer(files, folder.Path, move);
            ReloadIcons();
            return;
        }
        if (_draggingDesktopItems)
        {
            // Symbol auf diesen Monitor verschieben – die Datei bleibt, wo sie ist
            var before = files.ToDictionary(f => f, f => S.IconMonitors.TryGetValue(f, out var m) ? m : null);
            if (before.Values.All(m => m == Monitor.DeviceName)) return;
            foreach (var f in files) S.IconMonitors[f] = Monitor.DeviceName;
            FileUndo.Push("Symbol verschieben", () =>
            {
                foreach (var (f, m) in before) if (m is null) S.IconMonitors.Remove(f); else S.IconMonitors[f] = m;
                App.SaveSettings();
                ShellHost.Current?.RefreshDesktopIcons();
                return true;
            });
            App.SaveSettings();
            ShellHost.Current?.RefreshDesktopIcons();
            return;
        }
        bool sameDrive = string.Equals(Path.GetPathRoot(files[0]), Path.GetPathRoot(UserDesktop), StringComparison.OrdinalIgnoreCase);
        FileOps.Transfer(files, UserDesktop, move: sameDrive && !e.KeyStates.HasFlag(DragDropKeyStates.ControlKey));
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (Keyboard.FocusedElement is TextBox) return;
        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        var sel = Selection;
        var paths = SelectionPaths;
        if (ctrl && e.Key == Key.A) foreach (var i in _items) i.IsSelected = true;
        else if (ctrl && e.Key == Key.V) FileOps.Paste(UserDesktop);
        else if (ctrl && e.Key == Key.Z) { if (FileUndo.CanUndo) { FileUndo.Undo(); ReloadIcons(); } }
        else if (sel.Count == 0) return;
        else if (e.Key == Key.Enter) foreach (var i in sel) ShellActions.OpenFile(i.Path);
        else if (e.Key == Key.Space && sel.Count == 1 && sel[0].IsRealFile)
        {
            var list = _items.Where(i => i.IsRealFile).Select(i => i.Path).ToList();
            GlassDesk.App.Windows.QuickLookWindow.Toggle(list, Math.Max(0, list.IndexOf(sel[0].Path)), null);
        }
        else if (e.Key == Key.F2 && sel.Count == 1) sel[0].IsRenaming = true;
        else if (e.Key == Key.Delete) { if (FileOps.MoveToTrash(paths, null)) ReloadIcons(); }
        else if (ctrl && e.Key == Key.C) FileOps.CopyToClipboard(paths, cut: false);
        else if (ctrl && e.Key == Key.X) FileOps.CopyToClipboard(paths, cut: true);
        else return;
        e.Handled = true;
    }

    // ---------------- Menüs ----------------

    private static MenuItem Item(string header, Action action, string? gesture = null, bool enabled = true)
    {
        var mi = new MenuItem { Header = header, InputGestureText = gesture ?? string.Empty, IsEnabled = enabled };
        mi.Click += (_, _) => action();
        return mi;
    }

    private void NativeMenu(IReadOnlyList<string> paths) =>
        Dispatcher.BeginInvoke(() => { if (Win.GetCursorPos(out var p)) ShellNative.ShowContextMenu(Handle, paths, p.X, p.Y); }, DispatcherPriority.Background);

    private void Item_RightUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: FileItem item } fe) return;
        e.Handled = true;
        if (!item.IsSelected) { foreach (var i in _items) i.IsSelected = false; item.IsSelected = true; }
        var selection = Selection;
        var paths = SelectionPaths;
        var m = new ContextMenu { PlacementTarget = fe };
        m.Items.Add(Item("Öffnen", () => { foreach (var i in selection) ShellActions.OpenFile(i.Path); }, "Eingabe"));
        if (item.IsRealFile)
        {
            if (!item.IsFolder) m.Items.Add(Item("Öffnen mit …", () => FileOps.OpenWith(item.Path)));
            m.Items.Add(new Separator());
            m.Items.Add(Item("Ausschneiden", () => FileOps.CopyToClipboard(paths, true), "Strg+X"));
            m.Items.Add(Item("Kopieren", () => FileOps.CopyToClipboard(paths, false), "Strg+C"));
            m.Items.Add(Item("Als Pfad kopieren", () => Clipboard.SetText(string.Join(Environment.NewLine, paths.Select(p => $"\"{p}\"")))));
        }
        m.Items.Add(new Separator());
        m.Items.Add(Item("Umbenennen", () => item.IsRenaming = true, "F2", selection.Count == 1));
        m.Items.Add(Item("Vom Schreibtisch entfernen", () => RemoveFromDesktop(selection)));
        if (paths.Count > 0)
        {
            m.Items.Add(Item("In den Papierkorb legen", () => { if (FileOps.MoveToTrash(paths, null)) ReloadIcons(); }, "Entf"));
            m.Items.Add(new Separator());
            m.Items.Add(Item("Eigenschaften", () => ShellActions.ShowProperties(item.Path), "Alt+Eingabe"));
            m.Items.Add(Item("Weitere Optionen anzeigen", () => NativeMenu(paths)));
        }
        m.IsOpen = true;
    }

    private void SetIconSize(double size)
    {
        S.IconSize = size;
        App.SaveSettings();
        ShellHost.Current?.ApplyDesktopLayout();
    }

    private void Background_RightUp(object sender, MouseButtonEventArgs e)
    {
        if (e.Handled) return;
        foreach (var i in _items) i.IsSelected = false;
        var m = new ContextMenu { PlacementTarget = Root };
        m.Items.Add(Item("Neuer Ordner", () =>
        {
            if (ShellActions.CreateFolder(UserDesktop) is not { } created) return;
            ReloadIcons();
            if (_items.FirstOrDefault(i => string.Equals(i.Path, created, StringComparison.OrdinalIgnoreCase)) is { } item) { item.IsSelected = true; item.IsRenaming = true; }
        }, "Strg+Shift+N"));
        var create = new MenuItem { Header = "Neues Dokument" };
        foreach (var t in NewFileTemplates.Available())
            create.Items.Add(Item(t.Name, () =>
            {
                if (NewFileTemplates.Create(UserDesktop, t) is not { } created) return;
                ReloadIcons();
                if (_items.FirstOrDefault(i => string.Equals(i.Path, created, StringComparison.OrdinalIgnoreCase)) is { } item) { item.IsSelected = true; item.IsRenaming = true; }
            }));
        if (create.Items.Count > 0) m.Items.Add(create);
        m.Items.Add(Item("Einfügen", () => FileOps.Paste(UserDesktop), "Strg+V", FileOps.ClipboardHasFiles()));
        m.Items.Add(Item("Widerrufen", () => { FileUndo.Undo(); ReloadIcons(); }, "Strg+Z", FileUndo.CanUndo));
        m.Items.Add(new Separator());
        m.Items.Add(Item("App hinzufügen …", AppPickerWindow.ShowPicker));
        if (_isPrimary) m.Items.Add(Item("Widgets bearbeiten …", EditWidgets));
        if (S.HiddenItems.Count > 0)
            m.Items.Add(Item($"Entfernte Objekte wieder anzeigen ({S.HiddenItems.Count})", () => { S.HiddenItems.Clear(); App.SaveSettings(); ShellHost.Current?.RefreshDesktopIcons(); }));
        m.Items.Add(new Separator());

        var wallpapers = new MenuItem { Header = "Hintergrundbild ändern" };
        FillWallpaperMenu(wallpapers);
        m.Items.Add(wallpapers);
        var view = new MenuItem { Header = "Ansicht" };
        foreach (var (size, label) in new[] { (72.0, "Große Symbole"), (48.0, "Mittelgroße Symbole"), (32.0, "Kleine Symbole") })
        {
            var mi = Item(label, () => SetIconSize(size));
            mi.IsCheckable = true; mi.IsChecked = Math.Abs(S.IconSize - size) < 0.5;
            view.Items.Add(mi);
        }
        view.Items.Add(new Separator());
        view.Items.Add(Item("Darstellungsoptionen einblenden …", DesktopOptionsWindow.ShowWindow));
        m.Items.Add(view);
        var sort = new MenuItem { Header = "Sortieren nach" };
        foreach (var (key, label) in new[] { ("Name", "Name"), ("Kind", "Typ"), ("Date", "Änderungsdatum"), ("Size", "Größe") })
        {
            var mi = Item(label, () => { _sortBy = key; ReloadIcons(); });
            mi.IsCheckable = true; mi.IsChecked = _sortBy == key;
            sort.Items.Add(mi);
        }
        m.Items.Add(sort);
        var icons = Item("Desktopsymbole anzeigen", () => { S.ShowIcons = !S.ShowIcons; App.SaveSettings(); ShellHost.Current?.RefreshDesktops(); });
        icons.IsCheckable = true; icons.IsChecked = S.ShowIcons;
        var widgets = Item("Widgets anzeigen", () => { S.ShowWidgets = !S.ShowWidgets; App.SaveSettings(); ShellHost.Current?.RefreshDesktops(); });
        widgets.IsCheckable = true; widgets.IsChecked = S.ShowWidgets;
        m.Items.Add(icons);
        m.Items.Add(widgets);
        m.Items.Add(new Separator());
        m.Items.Add(Item("Anzeigeeinstellungen", () => ShellActions.Launch("ms-settings:display")));
        m.Items.Add(Item("GlassDesk-Einstellungen", ((App)Application.Current).OpenSettings));
        m.Items.Add(Item("Weitere Optionen anzeigen", () => NativeMenu([UserDesktop])));
        m.IsOpen = true;
        e.Handled = true;
    }

    private static void FillWallpaperMenu(MenuItem parent)
    {
        var current = WallpaperService.ResolvePath(S);
        foreach (var file in WallpaperService.AvailableWallpapers().Take(30))
        {
            var f = file;
            var mi = Item(WallpaperService.DisplayName(file), () => WallpaperService.SetWallpaper(f));
            mi.IsCheckable = true; mi.IsChecked = string.Equals(file, current, StringComparison.OrdinalIgnoreCase);
            parent.Items.Add(mi);
        }
        parent.Items.Add(new Separator());
        parent.Items.Add(Item("Bild auswählen …", () =>
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Hintergrundbild auswählen", Filter = "Bilder|*.jpg;*.jpeg;*.png;*.bmp;*.webp;*.tif;*.tiff;*.heic|Alle Dateien|*.*" };
            if (dlg.ShowDialog() == true) WallpaperService.SetWallpaper(dlg.FileName);
        }));
    }
}
