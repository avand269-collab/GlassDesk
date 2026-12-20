using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using GlassDesk.App.Services;
using GlassDesk.App.Widgets;
using GlassDesk.Core;
using GlassDesk.Design.Controls;

namespace GlassDesk.App.Shell;

/// <summary>Die Regler für Symbole auf dem Schreibtisch – im kleinen Fenster und in den Einstellungen.</summary>
public static class DesktopOptionsUi
{
    private static readonly DispatcherTimer Save = NewSaveTimer();

    private static DispatcherTimer NewSaveTimer()
    {
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        t.Tick += (_, _) => { t.Stop(); App.SaveSettings(); };
        return t;
    }

    private static void Changed()
    {
        ShellHost.Current?.ApplyDesktopLayout();
        Save.Stop();
        Save.Start();
    }

    public static IEnumerable<(string Label, UIElement Control)> Rows(FrameworkElement res)
    {
        var d = App.Settings.Desktop;
        UIElement Slider(double min, double max, double value, double step, string unit, Action<double> set)
        {
            var text = new TextBlock { Text = $"{value:0} {unit}", Width = 48, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.65, FontSize = 12 };
            var s = new Slider { Minimum = min, Maximum = max, Value = value, Width = 170, IsSnapToTickEnabled = true, TickFrequency = step, VerticalAlignment = VerticalAlignment.Center };
            s.ValueChanged += (_, e) => { text.Text = $"{e.NewValue:0} {unit}"; set(e.NewValue); Changed(); };
            return new StackPanel { Orientation = Orientation.Horizontal, Children = { s, text } };
        }
        yield return ("Symbolgröße", Slider(16, 128, d.IconSize, 4, "px", v => d.IconSize = v));
        yield return ("Rasterabstand", Slider(0, 60, d.GridSpacing, 2, "px", v => d.GridSpacing = v));
        yield return ("Textgröße", Slider(10, 16, d.TextSize, 1, "pt", v => d.TextSize = v));

        var pos = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (label, tag) in new[] { ("Unten", "Bottom"), ("Rechts", "Right") })
        {
            var r = new RadioButton { Content = label, GroupName = "desk-label-" + res.GetHashCode(), Style = (Style)res.FindResource("SegmentRadio"), IsChecked = d.LabelPosition == tag };
            r.Checked += (_, _) => { d.LabelPosition = tag; Changed(); };
            pos.Children.Add(r);
        }
        yield return ("Beschriftung", new Border { Style = (Style)res.FindResource("SegmentedControl"), Child = pos });
    }
}

/// <summary>Kleines Fenster "Darstellungsoptionen" wie im Finder.</summary>
public sealed class DesktopOptionsWindow : GlassWindow
{
    private static DesktopOptionsWindow? _open;

    public static void ShowWindow()
    {
        if (_open is not null) { _open.Activate(); return; }
        _open = new DesktopOptionsWindow();
        _open.Closed += (_, _) => { _open = null; App.TrimMemory(); };
        _open.Show();
    }

    private DesktopOptionsWindow()
    {
        Title = Loc.T("Schreibtisch");
        Width = 390; SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        TitleBarHeight = 44;
        ShowInSwitcher = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var stack = new StackPanel { Margin = new Thickness(18, 12, 18, 18) };
        stack.Children.Add(new DockPanel
        {
            Margin = new Thickness(-4, 0, 0, 12),
            Children = { new TrafficLights(), new TextBlock { Text = "Schreibtisch", FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 54, 0) } },
        });
        foreach (var (label, control) in DesktopOptionsUi.Rows(this))
        {
            var row = new DockPanel { Margin = new Thickness(0, 5, 0, 5) };
            DockPanel.SetDock(control, Dock.Right);
            row.Children.Add(control);
            row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
            stack.Children.Add(row);
        }
        Content = stack;
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }
}

/// <summary>Wählt eine App für den Schreibtisch. Es wird keine Datei angelegt.</summary>
public partial class AppPickerWindow : GlassWindow
{
    private static AppPickerWindow? _open;
    private List<Finder.FileItem> _all = new();
    /// <summary>true = die gewählte App kommt ins Dock, sonst auf den Schreibtisch.</summary>
    private bool _forDock;

    public static void ShowPicker() => ShowPicker(forDock: false);

    public static void ShowPicker(bool forDock)
    {
        if (_open is not null) { _open._forDock = forDock; _open.ApplyMode(); _open.Activate(); return; }
        _open = new AppPickerWindow { _forDock = forDock };
        _open.ApplyMode();
        _open.Closed += (_, _) => { _open = null; IconService.TrimFileIcons(); App.TrimMemory(); };
        _open.Show();
    }

    private AppPickerWindow()
    {
        InitializeComponent();
        Loaded += async (_, _) =>
        {
            Search.Focus();
            await SearchService.RefreshAppsAsync();
            _all = SearchService.AllApps.OrderBy(a => a.Title, StringComparer.CurrentCultureIgnoreCase)
                .Select(a => new Finder.FileItem { Path = a.Target, Name = a.Title, Type = Finder.FileItemType.App }).ToList();
            Filter();
        };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    private void ApplyMode()
    {
        Heading.Text = Loc.T(_forDock ? "App zum Dock hinzufügen" : "App zum Schreibtisch hinzufügen");
        Hint.Text = Loc.T(_forDock ? "Die App bleibt dauerhaft im Dock – entfernen per Rechtsklick." : "Es wird keine Datei angelegt. Das Symbol gibt es nur in GlassDesk.");
    }

    private void Filter()
    {
        var q = Search.Text.Trim();
        Apps.ItemsSource = q.Length == 0 ? _all : _all.Where(a => a.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase)).ToList();
    }

    private void Search_Changed(object sender, TextChangedEventArgs e) => Filter();

    private void Add(string target, string name)
    {
        if (_forDock) { DockWindow.PinToDock([target]); return; }
        var apps = App.Settings.Desktop.AddedApps;
        if (!apps.Any(a => string.Equals(a.Target, target, StringComparison.OrdinalIgnoreCase)))
            apps.Add(new DesktopAppEntry { Target = target, Name = name });
        App.Settings.Desktop.ShowIcons = true;
        App.SaveSettings();
        ShellHost.Current?.RefreshDesktops();
    }

    private void Apps_Click(object sender, MouseButtonEventArgs e)
    {
        if (Apps.SelectedItem is not Finder.FileItem app) return;
        Add(app.Path, app.Name);
        Close();
    }

    private void File_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Programm auswählen", Filter = "Programme|*.exe;*.lnk;*.bat;*.cmd|Alle Dateien|*.*" };
        if (dlg.ShowDialog(this) != true) return;
        Add(dlg.FileName, Path.GetFileNameWithoutExtension(dlg.FileName));
        Close();
    }
}

/// <summary>Widget-Galerie: Widgets ansehen und per Klick oder Ziehen auf den Schreibtisch legen.</summary>
public sealed class WidgetGalleryWindow : GlassWindow
{
    private static WidgetGalleryWindow? _open;
    private readonly DesktopWindow _desktop;
    private readonly WrapPanel _cards = new();
    private readonly ListBox _categories;
    private Point _press;
    private bool _pressed;

    public static void ShowFor(DesktopWindow desktop)
    {
        if (_open is not null) { _open.Activate(); return; }
        _open = new WidgetGalleryWindow(desktop);
        _open.Closed += (_, _) => { _open = null; App.TrimMemory(); };
        desktop.SetWidgetEditing(true);
        _open.Show();
    }

    private WidgetGalleryWindow(DesktopWindow desktop)
    {
        _desktop = desktop;
        Title = Loc.T("Widgets");
        Width = 860; Height = 340;
        ResizeMode = ResizeMode.NoResize;
        Topmost = true;
        ShowInSwitcher = false;
        TitleBarHeight = 0;
        WindowStartupLocation = WindowStartupLocation.Manual;
        double s = desktop.Monitor.DpiScale;
        Left = (desktop.Monitor.Bounds.Left + desktop.Monitor.Width / 2.0) / s - Width / 2;
        Top = desktop.Monitor.WorkArea.Bottom / s - Height - 12;

        _categories = new ListBox { Style = (Style)FindResource("SidebarList"), Width = 170, Margin = new Thickness(12, 12, 6, 12) };
        foreach (var c in new[] { "Alle Widgets" }.Concat(WidgetCatalog.All.Select(k => k.Category).Distinct())) _categories.Items.Add(new ListBoxItem { Content = c, Tag = c });
        _categories.SelectionChanged += (_, _) => Fill();
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _cards, Margin = new Thickness(6, 12, 8, 12) };
        var done = new Button { Content = "Fertig", Style = (Style)FindResource("AccentButton"), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 18, 14) };
        done.Click += (_, _) => Close();
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.Children.Add(_categories);
        Grid.SetColumn(scroll, 1);
        grid.Children.Add(scroll);
        Grid.SetColumn(done, 1);
        grid.Children.Add(done);
        Content = grid;
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Closed += (_, _) => _desktop.SetWidgetEditing(false);
        Loaded += (_, _) => _categories.SelectedIndex = 0;
    }

    private void Fill()
    {
        _cards.Children.Clear();
        var category = (_categories.SelectedItem as ListBoxItem)?.Tag as string;
        foreach (var kind in WidgetCatalog.All.Where(k => category is null or "Alle Widgets" || k.Category == category))
            _cards.Children.Add(Card(kind));
    }

    private FrameworkElement Card(WidgetKind kind)
    {
        var preview = kind.Create();
        preview.IsHitTestVisible = false;
        preview.Tag = null;
        var plus = new Border
        {
            Width = 24, Height = 24, CornerRadius = new CornerRadius(12), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(-6, -6, 0, 0),
            Background = new SolidColorBrush(Color.FromRgb(0x30, 0xD1, 0x58)), Child = new TextBlock { Text = "", FontFamily = (FontFamily)FindResource("SymbolFont"), FontSize = 11, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        var box = new Grid
        {
            Height = 112, Background = Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Left, Cursor = Cursors.Hand,
            Children = { new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Child = preview }, plus },
        };
        var card = new StackPanel
        {
            Margin = new Thickness(0, 0, 18, 14), Width = kind.Size == "Klein" ? 112 : 218,
            Children =
            {
                box,
                new TextBlock { Text = kind.Title, FontWeight = FontWeights.SemiBold, FontSize = 12, Margin = new Thickness(2, 6, 0, 0) },
                new TextBlock { Text = kind.Size, FontSize = 11, Opacity = 0.6, Margin = new Thickness(2, 0, 0, 0) },
            },
        };
        box.MouseLeftButtonDown += (_, e) => { _press = e.GetPosition(this); _pressed = true; };
        box.MouseMove += (_, e) =>
        {
            if (!_pressed || e.LeftButton != MouseButtonState.Pressed) return;
            var d = e.GetPosition(this) - _press;
            if (Math.Abs(d.X) < 8 && Math.Abs(d.Y) < 8) return;
            _pressed = false;
            DragDrop.DoDragDrop(box, new DataObject(DesktopWindow.WidgetDragFormat, kind.Id), DragDropEffects.Copy);
        };
        box.MouseLeftButtonUp += (_, _) => { if (_pressed) { _pressed = false; _desktop.AddWidget(kind.Id); } };
        return card;
    }
}
