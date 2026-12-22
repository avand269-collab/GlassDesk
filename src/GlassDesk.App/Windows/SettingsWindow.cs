using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using GlassDesk.App.Services;
using GlassDesk.App.Shell;
using GlassDesk.Core;
using GlassDesk.Design.Controls;
using GlassDesk.Design.Theming;
using GlassDesk.Interop;
using ThemeMode = GlassDesk.Core.ThemeMode;

namespace GlassDesk.App.Windows;

/// <summary>Systemeinstellungen wie auf dem Mac: Suche und farbige Seitenleiste links, Übersicht und Gruppen rechts.</summary>
public sealed class SettingsWindow : GlassWindow
{
    private sealed record Page(string Key, string Title, string Glyph, string From, string To, int Group, string About, string? WindowsUri = null, string Keywords = "");

    private static readonly Page[] Pages =
    [
        new("wifi", "WLAN", "", "#FF4CA6FF", "#FF0A6CFF", 0, "Verbinde diesen PC mit einem WLAN. Die Einstellungen liegen in Windows.", "ms-settings:network-wifi", "internet netzwerk"),
        new("bluetooth", "Bluetooth", "", "#FF4CA6FF", "#FF0A6CFF", 0, "Koppel Kopfhörer, Mäuse und andere Geräte.", "ms-settings:bluetooth", "geräte"),
        new("network", "Netzwerk", "", "#FF4CA6FF", "#FF0A6CFF", 0, "Ethernet, VPN und Proxy findest du in den Windows-Einstellungen.", "ms-settings:network", "ethernet vpn"),
        new("general", "Allgemein", "", "#FFA8A8AE", "#FF76767C", 1, "Verwalte GlassDesk: Informationen, Autostart, Funktionen und die Wiederherstellung.", null, "info version autostart"),
        new("access", "Bedienungshilfen", "", "#FF4CA6FF", "#FF0A6CFF", 1, "Anzeige, Zeiger und Eingabehilfen in Windows.", "ms-settings:easeofaccess", "sehen hören"),
        new("appearance", "Erscheinungsbild", "", "#FF3A3A3E", "#FF111114", 1, "Hell oder dunkel, Akzentfarbe und das Liquid-Glass-Material.", null, "dunkel hell farbe liquid glas transparenz"),
        new("features", "Control Center", "", "#FFA8A8AE", "#FF76767C", 1, "Funktionen ein- und ausschalten. Jede ausgeschaltete Funktion spart Speicher.", null, "funktionen suche explorer maus"),
        new("dock", "Schreibtisch & Dock", "", "#FF3A3A3E", "#FF111114", 1, "Dock, Menüleiste und die Symbole auf dem Schreibtisch.", null, "symbole größe taskleiste raster"),
        new("island", "Dynamic Island", "pill", "#FF3A3A3E", "#FF000000", 1, "Die Insel oben in der Mitte zeigt Musik, Lautstärke, Termine und Timer.", null, "notch insel"),
        new("display", "Displays", "", "#FF4CA6FF", "#FF0A6CFF", 1, "Auflösung, Skalierung und Anordnung der Monitore.", "ms-settings:display", "monitor bildschirm"),
        new("wallpaper", "Hintergrundbild", "", "#FF69D4F5", "#FF1E9BD8", 1, "Wähle ein Bild für deinen Schreibtisch.", null, "bild"),
        new("widgets", "Widgets", "", "#FFB08CFF", "#FF7A4DE8", 1, "Lege Widgets auf den Schreibtisch und stelle das Wetter ein.", null, "wetter kalender uhr"),
        new("notifications", "Mitteilungen", "", "#FFFF6B5E", "#FFE8332A", 2, "Welche Apps dir Mitteilungen schicken dürfen.", "ms-settings:notifications", "benachrichtigung"),
        new("sound", "Ton", "", "#FFFF6FA0", "#FFE8336F", 2, "Ausgabegerät, Eingabegerät und Lautstärke.", "ms-settings:sound", "lautstärke"),
        new("battery", "Batterie", "\uE83F", "#FF4CD964", "#FF20A83F", 2, "Akkustand, Energiesparmodus und Netzbetrieb dieses Laptops.", null, "akku energie strom laptop laden"),
        new("focus", "Fokus", "", "#FF7D7AFF", "#FF4B47D6", 2, "Nicht stören und Benachrichtigungsassistent.", "ms-settings:quiethours", "nicht stören"),
        new("keyboard", "Tastatur", "", "#FFA8A8AE", "#FF76767C", 3, "Tastenkombinationen von GlassDesk.", null, "kurzbefehle hotkey strg"),
        new("icons", "Icons & Assets", "", "#FFFFB340", "#FFF58A07", 3, "Eigene Symbole und wie sie zugeordnet werden.", null, "symbole bilder"),
        new("privacy", "Datenschutz & Sicherheit", "\uE72E", "#FF4CA6FF", "#FF0A6CFF", 3, "Was GlassDesk lesen darf – du entscheidest. Nichts davon verlässt deinen PC.", null, "berechtigung privat mitteilungen erlaubnis"),
        new("memory", "Speicher & Leistung", "", "#FF4CD964", "#FF20A83F", 3, "Sieh, wie viel Arbeitsspeicher GlassDesk belegt, und gib ungenutzten frei.", null, "ram leistung"),
    ];

    private static readonly Dictionary<string, (string Title, string Parent)> SubPages = new()
    {
        ["about"] = ("Info", "general"),
        ["login"] = ("Anmeldung", "general"),
        ["recovery"] = ("Sicherheit & Wiederherstellung", "general"),
        ["account"] = ("Konto", "general"),
    };

    private readonly ListBox _nav;
    private readonly TextBox _search = new();
    private readonly StackPanel _content = new() { Margin = new Thickness(22, 0, 26, 30), MaxWidth = 700, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ScrollViewer _scroll;
    private readonly Button _back, _forward;
    private readonly TextBlock _title = new();
    private readonly DispatcherTimer _rebuildShell = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly DispatcherTimer _islandRefresh = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly DispatcherTimer _memory = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly List<string> _history = new();
    private int _at = -1;
    private bool _navigating;
    private string _current = "general";
    private Action? _memoryTick;
    private App Application => (App)System.Windows.Application.Current;

    public SettingsWindow(string? page = null)
    {
        Title = Loc.T("Systemeinstellungen");
        Width = 900; Height = 720; MinWidth = 780; MinHeight = 520;
        Material = GlassMaterial.Solid;
        TitleBarHeight = 52;
        WindowCornerRadius = new CornerRadius(16);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        _rebuildShell.Tick += (_, _) => { _rebuildShell.Stop(); ShellHost.Current?.Rebuild(); };
        _islandRefresh.Tick += (_, _) => { _islandRefresh.Stop(); ShellHost.Current?.RefreshIsland(); };
        _memory.Tick += (_, _) => _memoryTick?.Invoke();

        _title.Style = (Style)FindResource("HeadlineText");
        _title.VerticalAlignment = VerticalAlignment.Center;
        _title.Margin = new Thickness(10, 0, 0, 0);

        _search.Style = (Style)FindResource("SearchBox");
        _search.Tag = "Suchen";
        _search.Margin = new Thickness(12, 0, 12, 10);
        System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(_search, true);
        _search.TextChanged += (_, _) => BuildNav();

        _nav = new ListBox { Style = (Style)FindResource("SidebarList"), Margin = new Thickness(8, 0, 8, 8) };
        _nav.SelectionChanged += (_, _) =>
        {
            UpdateNavSelection();
            if (!_navigating && _nav.SelectedItem is ListBoxItem { Tag: string k }) Navigate(k);
        };

        var sidebar = new Border { BorderThickness = new Thickness(0, 0, 1, 0) };
        sidebar.SetResourceReference(BackgroundProperty, "SidebarPanelBrush");
        sidebar.SetResourceReference(Border.BackgroundProperty, "SidebarPanelBrush");
        sidebar.SetResourceReference(Border.BorderBrushProperty, "SeparatorBrush");
        var lights = new TrafficLights { Margin = new Thickness(16, 18, 0, 16), HorizontalAlignment = HorizontalAlignment.Left };
        var top = new StackPanel { Children = { lights, _search, Profile() } };
        DockPanel.SetDock(top, Dock.Top);
        sidebar.Child = new DockPanel { Children = { top, _nav } };

        _back = Chevron("", () => Go(-1));
        _forward = Chevron("", () => Go(1));
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(14, 0, 0, 0), Children = { _back, _forward, _title } };
        _scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _content };
        var right = new Grid();
        right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(52) });
        right.RowDefinitions.Add(new RowDefinition());
        right.Children.Add(bar);
        Grid.SetRow(_scroll, 1);
        right.Children.Add(_scroll);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(250) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.Children.Add(sidebar);
        Grid.SetColumn(right, 1);
        grid.Children.Add(right);
        Content = grid;

        BuildNav();
        Loaded += (_, _) => ShowPage(page ?? "general");
        ThemeManager.Changed += OnThemeChanged;
        Closed += (_, _) => { ThemeManager.Changed -= OnThemeChanged; _memory.Stop(); MemoryService.Schedule(); };
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        UpdateNavSelection();
        if (_current == "appearance") Render("appearance");
    }

    public void ShowPage(string key) => Navigate(key);

    private void Navigate(string key)
    {
        if (_at >= 0 && _history[_at] == key) { Render(key); return; }
        if (_at < _history.Count - 1) _history.RemoveRange(_at + 1, _history.Count - _at - 1);
        _history.Add(key);
        _at = _history.Count - 1;
        Render(key);
    }

    private void Go(int delta)
    {
        int next = _at + delta;
        if (next < 0 || next >= _history.Count) return;
        _at = next;
        Render(_history[_at]);
    }

    private static void Save() => App.SaveSettings();
    private void RebuildShellSoon() { _rebuildShell.Stop(); _rebuildShell.Start(); }
    private void IslandChanged() { Save(); _islandRefresh.Stop(); _islandRefresh.Start(); }

    // ================= Seitenleiste =================

    private static Border Tile(string glyph, string from, string to, double size)
    {
        var brush = new LinearGradientBrush((Color)ColorConverter.ConvertFromString(from), (Color)ColorConverter.ConvertFromString(to), 90);
        brush.Freeze();
        return new Border
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(size * 0.24), Background = brush,
            Child = glyph == "pill"
                ? new Border { Width = size * 0.58, Height = size * 0.2, CornerRadius = new CornerRadius(size * 0.1), Background = Brushes.White, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, size * 0.2, 0, 0) }
                : new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe Fluent Icons"), FontSize = size * 0.58, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
    }

    /// <summary>Oben in der Seitenleiste wie auf dem Mac: das angemeldete Konto – hier das Windows-Konto.</summary>
    private FrameworkElement Profile()
    {
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal, Margin = new Thickness(14, 0, 12, 12), Background = Brushes.Transparent, Cursor = Cursors.Hand,
            Children =
            {
                Avatar(40),
                new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), Children =
                {
                    new TextBlock { Text = WindowsAccount.DisplayName, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 170 },
                    new TextBlock { Text = WindowsAccount.Email ?? "Lokales Windows-Konto", Style = (Style)FindResource("CaptionText"), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 170 },
                } },
            },
        };
        row.MouseLeftButtonUp += (_, _) => Navigate("account");
        return row;
    }

    private static FrameworkElement Avatar(double size)
    {
        var circle = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size / 2) };
        if (WindowsAccount.Picture((int)(size * 2)) is { } img) circle.Background = new ImageBrush(img) { Stretch = Stretch.UniformToFill };
        else
        {
            circle.Background = new LinearGradientBrush(Color.FromRgb(0xA8, 0xA8, 0xAE), Color.FromRgb(0x76, 0x76, 0x7C), 90);
            circle.Child = new TextBlock { Text = WindowsAccount.Initials, Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, FontSize = size * 0.38, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        }
        return circle;
    }

    private void BuildNav()
    {
        var q = _search.Text.Trim();
        _navigating = true;
        _nav.Items.Clear();
        int group = -1;
        foreach (var p in Pages.Where(p => (p.Key != "battery" || App.IsLaptop)).Where(p => q.Length == 0 || p.Title.Contains(q, StringComparison.CurrentCultureIgnoreCase) || p.Keywords.Contains(q, StringComparison.CurrentCultureIgnoreCase)))
        {
            if (group >= 0 && p.Group != group) _nav.Items.Add(new ListBoxItem { Height = 10, IsHitTestVisible = false, Focusable = false });
            group = p.Group;
            var text = new TextBlock { Text = p.Title, VerticalAlignment = VerticalAlignment.Center };
            var tile = Tile(p.Glyph, p.From, p.To, 21);
            tile.Margin = new Thickness(0, 0, 9, 0);
            _nav.Items.Add(new ListBoxItem { Tag = p.Key, Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { tile, text } } });
        }
        MarkNav();
        _navigating = false;
    }

    private void MarkNav()
    {
        var root = SubPages.TryGetValue(_current, out var sub) ? sub.Parent : _current;
        _nav.SelectedItem = _nav.Items.OfType<ListBoxItem>().FirstOrDefault(i => i.Tag as string == root);
        UpdateNavSelection();
    }

    /// <summary>Die gewählte Seite wird wie auf dem Mac in der Akzentfarbe markiert.</summary>
    private void UpdateNavSelection()
    {
        _nav.Resources["SidebarSelectionBrush"] = FindResource("AccentBrush");
        foreach (var item in _nav.Items.OfType<ListBoxItem>())
        {
            if (item.Content is not StackPanel { Children: [_, TextBlock text] }) continue;
            if (item.IsSelected) text.SetResourceReference(TextBlock.ForegroundProperty, "OnAccentBrush");
            else text.ClearValue(TextBlock.ForegroundProperty);
        }
    }

    private Button Chevron(string glyph, Action click)
    {
        var b = new Button { Style = (Style)FindResource("ToolbarButton"), Content = glyph, FontSize = 13 };
        b.Click += (_, _) => click();
        return b;
    }

    // ================= Bausteine =================

    private Border Group(params UIElement[] rows)
    {
        var stack = new StackPanel();
        for (int i = 0; i < rows.Length; i++)
        {
            if (i > 0) stack.Children.Add(new Border { Style = (Style)FindResource("RowSeparator") });
            stack.Children.Add(rows[i]);
        }
        return new Border { Style = (Style)FindResource("SettingsGroup"), Child = stack, Margin = new Thickness(0, 0, 0, 14) };
    }

    private DockPanel Row(string label, UIElement? control, string? hint = null)
    {
        var d = new DockPanel { Style = (Style)FindResource("SettingsRow") };
        if (control is not null)
        {
            DockPanel.SetDock(control, Dock.Right);
            if (control is FrameworkElement fe) fe.VerticalAlignment = VerticalAlignment.Center;
            d.Children.Add(control);
        }
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 7, 16, 7) };
        text.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap });
        if (hint is not null) text.Children.Add(new TextBlock { Text = hint, Style = (Style)FindResource("CaptionText"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
        d.Children.Add(text);
        return d;
    }

    private FrameworkElement NavRow(string glyph, string from, string to, string title, Action click)
    {
        var chevron = new TextBlock { Text = "", FontFamily = new FontFamily("Segoe Fluent Icons"), FontSize = 10, Opacity = 0.45, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(chevron, Dock.Right);
        var tile = Tile(glyph, from, to, 24);
        tile.Margin = new Thickness(0, 0, 10, 0);
        DockPanel.SetDock(tile, Dock.Left);
        var row = new DockPanel { Height = 46, Background = Brushes.Transparent, LastChildFill = true, Cursor = Cursors.Hand, Children = { chevron, tile, new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center } } };
        row.MouseLeftButtonUp += (_, _) => click();
        return row;
    }

    private void Hero(Page p)
    {
        FrameworkElement icon = Tile(p.Glyph, p.From, p.To, 62);
        if (p.Key == "general" && IconService.FindAsset("ms-settings:") is { } asset && IconService.LoadImageFile(asset, 128) is { } img)
            icon = new Image { Source = img, Width = 68, Height = 68 };
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        _content.Children.Add(new Border
        {
            Style = (Style)FindResource("SettingsGroup"), Padding = new Thickness(24, 20, 24, 20), Margin = new Thickness(0, 0, 0, 14),
            Child = new StackPanel { Children =
            {
                icon,
                new TextBlock { Text = p.Title, Style = (Style)FindResource("Title2Text"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 4) },
                new TextBlock { Text = p.About, Style = (Style)FindResource("SecondaryText"), TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 460, HorizontalAlignment = HorizontalAlignment.Center },
            } },
        });
    }

    private CheckBox Toggle(bool value, Action<bool> changed)
    {
        var t = new CheckBox { Style = (Style)FindResource("ToggleSwitch"), IsChecked = value };
        t.Click += (_, _) => changed(t.IsChecked == true);
        return t;
    }

    private Border Segmented(IEnumerable<(string label, string tag)> options, string selected, Action<string> changed)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        var group = Guid.NewGuid().ToString();
        foreach (var (label, tag) in options)
        {
            var r = new RadioButton { Content = label, Tag = tag, GroupName = group, Style = (Style)FindResource("SegmentRadio"), IsChecked = tag == selected };
            r.Checked += (_, _) => changed(tag);
            panel.Children.Add(r);
        }
        return new Border { Style = (Style)FindResource("SegmentedControl"), Child = panel };
    }

    private static Slider SliderFor(double min, double max, double value, Action<double> changed, double width = 220)
    {
        var s = new Slider { Minimum = min, Maximum = max, Value = value, Width = width };
        s.ValueChanged += (_, e) => changed(e.NewValue);
        return s;
    }

    private Button Btn(string text, Action click, bool accent = false)
    {
        var b = new Button { Content = text, Margin = new Thickness(8, 0, 0, 0) };
        if (accent) b.Style = (Style)FindResource("AccentButton");
        b.Click += (_, _) => click();
        return b;
    }

    private TextBlock Section(string text) => new() { Text = text, Style = (Style)FindResource("GroupTitleText"), Margin = new Thickness(4, 6, 0, 8) };
    private TextBlock Value(string text) => new() { Text = text, Style = (Style)FindResource("SecondaryText") };

    // ================= Seiten =================

    private void Render(string key)
    {
        _current = key;
        _memory.Stop();
        _memoryTick = null;
        _content.Children.Clear();
        _scroll.ScrollToTop();
        _back.IsEnabled = _at > 0;
        _forward.IsEnabled = _at < _history.Count - 1;
        _navigating = true;
        MarkNav();
        _navigating = false;
        var page = Pages.FirstOrDefault(p => p.Key == key);
        _title.Text = Loc.T(page?.Title ?? (SubPages.TryGetValue(key, out var sub) ? sub.Title : ""));
        if (page is not null) Hero(page);
        if (page?.WindowsUri is { } uri) { WindowsPage(page, uri); return; }
        switch (key)
        {
            case "general": General(); break;
            case "about": About(); break;
            case "account": AccountPage(); break;
            case "login": Login(); break;
            case "recovery": Recovery(); break;
            case "features": Features(); break;
            case "appearance": Appearance(); break;
            case "wallpaper": Wallpapers(); break;
            case "dock": DockPage(); break;
            case "island": IslandPage(); break;
            case "widgets": WidgetsPage(); break;
            case "keyboard": Keyboard(); break;
            case "icons": Icons(); break;
            case "memory": MemoryPage(); break;
            case "privacy": PrivacyPage(); break;
            case "battery": BatteryPage(); break;
        }
    }

    /// <summary>Schalter für WLAN oder Bluetooth – wird über Windows geschaltet und danach neu gelesen.</summary>
    private CheckBox RadioToggle(bool bluetooth)
    {
        var toggle = new CheckBox { Style = (Style)FindResource("ToggleSwitch"), IsEnabled = false };
        global::Windows.Devices.Radios.Radio? radio = null;
        async void Load()
        {
            var (wifi, bt, _) = await RadioService.GetAsync();
            radio = bluetooth ? bt : wifi;
            toggle.IsChecked = radio?.State == global::Windows.Devices.Radios.RadioState.On;
            toggle.IsEnabled = radio is not null;
            if (radio is null) toggle.ToolTip = "Kein Adapter gefunden";
        }
        toggle.Click += async (_, _) =>
        {
            if (radio is null) return;
            toggle.IsEnabled = false;
            await RadioService.SetAsync(radio, toggle.IsChecked == true);
            Load();
        };
        Load();
        return toggle;
    }

    private void WindowsPage(Page p, string uri)
    {
        var rows = new List<UIElement>();
        if (p.Key == "wifi")
        {
            rows.Add(Row("WLAN", RadioToggle(bluetooth: false)));
            rows.Add(Row("Verfügbare Netzwerke", Btn("Anzeigen", () => ShellActions.Launch("ms-availablenetworks:"))));
        }
        else if (p.Key == "bluetooth")
        {
            rows.Add(Row("Bluetooth", RadioToggle(bluetooth: true)));
            rows.Add(Row("Gerät hinzufügen", Btn("Gerät koppeln …", () => ShellActions.Launch("ms-settings:connecteddevices"))));
            var f = App.Settings.Features;
            rows.Add(Row("AirPods-Karte beim Öffnen des Case", Toggle(f.AirPodsPopup, on => { f.AirPodsPopup = on; Save(); if (on) AirPodsService.Start(); else AirPodsService.Stop(); }),
                "Zeigt Akku von links, rechts und Case. Hört nur auf Bluetooth-Signale direkt neben dem PC."));
            rows.Add(Row("Automatisch verbinden", Toggle(f.AirPodsAutoConnect, on => { f.AirPodsAutoConnect = on; Save(); }), "Gekoppelte AirPods verbinden sich beim Öffnen des Case – wie am iPhone."));
            rows.Add(Row("Karte testen", Btn("Anzeigen", () => Shell.AirPodsWindow.ShowFor(AirPodsService.Current ?? new PodStatus("AirPods Pro (2. Generation)", new Battery(80, false), new Battery(70, false), new Battery(100, true), true, -40, DateTime.UtcNow)))));
        }
        else if (p.Key == "display")
        {
            foreach (var (m, i) in Monitors.All().Select((m, i) => (m, i)))
            {
                var slider = SliderFor(0, 100, 50, _ => { });
                slider.IsEnabled = false;
                var monitor = m;
                var value = Value("…");
                _ = Task.Run(() => Brightness.Get(monitor.Handle)).ContinueWith(t => Dispatcher.BeginInvoke(() =>
                {
                    if (t.Result is not { } v) { value.Text = "Nicht per Software steuerbar"; return; }
                    slider.Value = v * 100; slider.IsEnabled = true; value.Text = "";
                    slider.ValueChanged += (_, e) => { var level = e.NewValue / 100; _ = Task.Run(() => Brightness.Set(monitor.Handle, level)); };
                }), TaskScheduler.Default);
                rows.Add(Row($"Helligkeit {(m.IsPrimary ? "Hauptmonitor" : $"Monitor {i + 1}")}", new StackPanel { Orientation = Orientation.Horizontal, Children = { value, slider } }, $"{m.Width}×{m.Height}"));
            }
            rows.Add(Row("Nachtmodus", Btn("Öffnen", () => ShellActions.Launch("ms-settings:nightlight"))));
        }
        else if (p.Key == "sound" && Audio.Get() is { } snd)
        {
            rows.Add(Row("Stumm", Toggle(snd.muted, on => Audio.SetMute(on))));
        }
        if (p.Key is "wifi" or "network")
        {
            var (name, wlan, connected) = NetworkService.Current();
            rows.Add(Row("Status", Value(connected ? $"Verbunden: {name}" : "Nicht verbunden")));
            if (p.Key == "wifi" && connected && !wlan) rows.Add(Row("Hinweis", Value("Dieser PC ist per Kabel verbunden")));
        }
        else if (p.Key == "sound" && Audio.Get() is { } audio)
        {
            rows.Add(Row("Ausgabegerät", Value(audio.device)));
            rows.Add(Row("Lautstärke", SliderFor(0, 1, audio.level, v => Audio.SetLevel((float)v))));
        }
        else if (p.Key == "display")
            rows.Add(Row("Monitore", Value(string.Join(", ", Monitors.All().Select(m => $"{m.Width}×{m.Height}")))));
        rows.Add(Row("Alle Optionen", Btn("In Windows öffnen", () => ShellActions.Launch(uri), accent: true)));
        _content.Children.Add(Group(rows.ToArray()));
        if (p.Key == "sound") AudioSharePage();
    }

    /// <summary>Ton teilen: zum Beispiel AirPods und ein Headset gleichzeitig – für Gäste.</summary>
    private void AudioSharePage()
    {
        var f = App.Settings.Features;
        var outputs = AudioShare.Outputs();
        Log.Info($"Ton teilen: {outputs.Count} Ausgabegerät(e) gefunden" + (AudioShare.ListError is { } le ? $" – {le}" : ""));
        var source = outputs.FirstOrDefault(o => o.IsDefault);
        // Echte Kopfhörer zuerst, Monitor-Lautsprecher danach, virtuelle Geräte (Kabel, Stimmverzerrer …) ganz hinten
        static int Score(AudioShare.Device d)
        {
            string n = d.Name;
            bool Has(params string[] w) => w.Any(x => n.Contains(x, StringComparison.OrdinalIgnoreCase));
            if (Has("Virtual", "VB-Audio", "CABLE", "Voicemod", "Dummy", "Steam Streaming", "Broadcast")) return -10;
            if (Has("Headset", "Kopfhörer", "Headphone", "AirPods", "Buds")) return 5;
            if (Has("AMD High Definition", "NVIDIA High Definition", "Intel(R) Display", "HDMI", "DisplayPort")) return -2;
            return 0;
        }
        var others = outputs.Where(o => !o.IsDefault).OrderByDescending(Score).ToList();
        if (f.AudioShareDevice is null || others.All(o => o.Id != f.AudioShareDevice)) { f.AudioShareDevice = others.FirstOrDefault()?.Id; Save(); }

        var status = Value("");
        void Refresh() => status.Text = Loc.T(AudioShare.IsRunning ? "Läuft" : AudioShare.LastError is { } err ? "Fehler: " + err : "Aus");

        var pick = new Button { Content = others.FirstOrDefault(o => o.Id == f.AudioShareDevice)?.Name ?? Loc.T("Kein zweites Gerät"), Margin = new Thickness(8, 0, 0, 0), MaxWidth = 260 };
        pick.IsEnabled = others.Count > 0;
        pick.Click += (_, _) =>
        {
            var menu = new ContextMenu { PlacementTarget = pick, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            // Das Hauptgerät (Windows-Standard) steht mit drin, damit man sieht, dass es erkannt wurde
            if (source is not null)
                menu.Items.Add(new MenuItem { Header = $"{source.Name}  ·  {Loc.T("Hauptgerät")}", IsEnabled = false });
            foreach (var o in others)
            {
                var item = new MenuItem { Header = o.Name, IsCheckable = true, IsChecked = o.Id == f.AudioShareDevice };
                item.Click += (_, _) =>
                {
                    f.AudioShareDevice = o.Id; Save(); pick.Content = o.Name;
                    if (AudioShare.IsRunning) AudioShare.Start(o.Id, f.AudioShareDelayMs);
                };
                menu.Items.Add(item);
            }
            menu.IsOpen = true;
        };

        var toggle = Toggle(AudioShare.IsRunning, on =>
        {
            if (on && f.AudioShareDevice is { } id) AudioShare.Start(id, f.AudioShareDelayMs);
            else AudioShare.Stop();
            Dispatcher.BeginInvoke(Refresh, System.Windows.Threading.DispatcherPriority.Background);
        });
        toggle.IsEnabled = others.Count > 0;

        var delayText = Value($"{f.AudioShareDelayMs} ms");
        var delay = SliderFor(0, 500, f.AudioShareDelayMs, v =>
        {
            f.AudioShareDelayMs = (int)Math.Round(v / 10) * 10;
            AudioShare.DelayMs = f.AudioShareDelayMs;
            delayText.Text = $"{f.AudioShareDelayMs} ms";
            Save();
        }, 180);
        Refresh();

        _content.Children.Add(Section("Ausgabegeräte"));
        var devices = new List<UIElement>();
        foreach (var o in outputs.OrderByDescending(o => o.IsDefault).ThenByDescending(Score))
            devices.Add(Row(o.Name, Value(o.IsDefault ? "Hauptgerät (Windows-Standard)" : Score(o) < 0 ? "Virtuell / Monitor" : "Bereit")));
        devices.Add(Row("Gerät fehlt?", Btn("Windows-Toneinstellungen", () => ShellActions.Launch("ms-settings:sound")),
            "Hier stehen alle Geräte, die gerade angeschlossen und eingeschaltet sind. Kabel-Headsets heißen bei Windows oft „Lautsprecher“ oder „Kopfhörer“ mit dem Namen der Soundkarte. Bluetooth-Geräte erst verbinden."));
        _content.Children.Add(Group(devices.ToArray()));

        _content.Children.Add(Section("Ton teilen"));
        _content.Children.Add(Group(
            Row("Ton teilen", toggle, $"{Loc.T("Spielt den Ton von")} „{source?.Name ?? "?"}“ {Loc.T("zusätzlich auf einem zweiten Gerät – z. B. AirPods und ein Headset für Gäste.")}"),
            Row("Zweites Gerät", pick),
            Row("Verzögerung", new StackPanel { Orientation = Orientation.Horizontal, Children = { delayText, delay } },
                "Bluetooth hinkt etwas hinterher. Hört ihr ein Echo, verschiebe den Regler, bis beide gleich klingen."),
            Row("Status", status)));
    }

    /// <summary>Wie die Startseite der Windows-Einstellungen: Gerät, Verbindung und Windows Update auf einen Blick.</summary>
    private FrameworkElement DeviceCard()
    {
        var rename = new TextBlock { Text = "Umbenennen", Cursor = Cursors.Hand, Margin = new Thickness(0, 3, 0, 0) };
        rename.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
        rename.MouseLeftButtonUp += (_, _) => ShellActions.Launch("ms-settings:about");
        var pc = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children =
        {
            new TextBlock { Text = Environment.MachineName, Style = (Style)FindResource("HeadlineText") },
            new TextBlock { Text = WindowsAccount.Model() ?? "Windows-PC", Style = (Style)FindResource("SecondaryText") },
            rename,
        } };
        var (net, wlan, connected) = NetworkService.Current();
        FrameworkElement Status(string glyph, string title, string sub, string uri)
        {
            var p = new DockPanel { Margin = new Thickness(0, 0, 0, 10), Background = Brushes.Transparent, Cursor = Cursors.Hand };
            var g = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe Fluent Icons"), FontSize = 18, Margin = new Thickness(0, 2, 10, 0), VerticalAlignment = VerticalAlignment.Top };
            g.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
            DockPanel.SetDock(g, Dock.Left);
            p.Children.Add(g);
            p.Children.Add(new StackPanel { Children = { new TextBlock { Text = title, FontWeight = FontWeights.SemiBold }, new TextBlock { Text = sub, Style = (Style)FindResource("CaptionText") } } });
            p.MouseLeftButtonUp += (_, _) => ShellActions.Launch(uri);
            return p;
        }
        var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children =
        {
            Status(wlan ? "\uE701" : "\uE839", connected ? net : "Keine Verbindung", connected ? "Verbunden" : "Netzwerk öffnen", wlan ? "ms-settings:network-wifi" : "ms-settings:network"),
            Status("\uE895", "Windows Update", "Nach Updates suchen", "ms-settings:windowsupdate"),
        } };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var screen = new Border { Width = 96, Height = 62, CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 16, 0), Background = new LinearGradientBrush(Color.FromRgb(0x2B, 0x5C, 0xD6), Color.FromRgb(0x0E, 0x22, 0x5A), 90), BorderThickness = new Thickness(3) };
        screen.SetResourceReference(Border.BorderBrushProperty, "SeparatorBrush");
        grid.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { screen, pc } });
        Grid.SetColumn(right, 1);
        grid.Children.Add(right);
        return new Border { Style = (Style)FindResource("SettingsGroup"), Padding = new Thickness(18, 16, 18, 8), Margin = new Thickness(0, 0, 0, 14), Child = grid };
    }

    private void AccountPage()
    {
        var head = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Children = { Avatar(84) } };
        head.Children.Add(new TextBlock { Text = WindowsAccount.DisplayName, Style = (Style)FindResource("Title2Text"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 2) });
        head.Children.Add(new TextBlock { Text = WindowsAccount.Email ?? "Lokales Windows-Konto", Style = (Style)FindResource("SecondaryText"), HorizontalAlignment = HorizontalAlignment.Center });
        _content.Children.Add(new Border { Style = (Style)FindResource("SettingsGroup"), Padding = new Thickness(24, 20, 24, 20), Margin = new Thickness(0, 0, 0, 14), Child = head });
        _content.Children.Add(Group(
            Row("Kontoinformationen und Bild", Btn("In Windows öffnen", () => ShellActions.Launch("ms-settings:yourinfo"), accent: true)),
            Row("Anmeldeoptionen", Btn("Öffnen", () => ShellActions.Launch("ms-settings:signinoptions"))),
            Row("Gerätename", Value(Environment.MachineName))));
    }

    private void General()
    {
        const string gray = "#FFA8A8AE", dark = "#FF76767C";
        _content.Children.Add(DeviceCard());
        _content.Children.Add(Group(
            NavRow("", gray, dark, "Info", () => Navigate("about")),
            NavRow("", gray, dark, "Anmeldung", () => Navigate("login")),
            NavRow("", gray, dark, "Funktionen", () => Navigate("features")),
            NavRow("", "#FF4CD964", "#FF20A83F", "Speicher & Leistung", () => Navigate("memory"))));
        _content.Children.Add(Group(NavRow("", "#FF4CA6FF", "#FF0A6CFF", "Sicherheit & Wiederherstellung", () => Navigate("recovery"))));
        var a = App.Settings.Appearance;
        _content.Children.Add(Group(
            Row("Sprache", Segmented([("Auto", "Auto"), ("Deutsch", "de"), ("English", "en")], a.Language, l =>
            {
                a.Language = l;
                Save();
                if (GlassDesk.App.Windows.MacAlert.Ask(this, Loc.T("Nach Neustart aktiv"), Loc.T("Wird nach einem Neustart von GlassDesk übernommen."), Loc.T("Jetzt neu starten"), Loc.T("Später")))
                    App.Restart();
            }), "Auto = wie Windows."),
            Row("Gerät", Segmented([("PC", "PC"), ("Laptop", "Laptop")], App.IsLaptop ? "Laptop" : "PC", d =>
            {
                App.Settings.DeviceType = d;
                Save();
                BuildNav();
                ShellHost.Current?.Rebuild();
            }), "Laptop zeigt Akku in der Menüleiste und die Batterie-Einstellungen.")));
        _content.Children.Add(Group(BackupRow(),
            Row("Einstellungsdatei", Btn("Im Ordner zeigen", () =>
            {
                if (File.Exists(AppPaths.KeptSettingsFile)) System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{AppPaths.KeptSettingsFile}\"")?.Dispose();
            }), "Einstellungen.json im Programmordner – bleibt beim Deinstallieren und Neuinstallieren erhalten.")));
    }

    /// <summary>Einstellungen werden jeden Tag automatisch gesichert – hier lässt sich ein älterer Stand zurückholen.</summary>
    private UIElement BackupRow()
    {
        var backups = SettingsStore.Backups();
        if (backups.Count == 0) return Row("Sicherung", Btn("Jetzt sichern", () => { Save(); SettingsStore.BackupNow(); Render("general"); }), "Deine Einstellungen werden jeden Tag automatisch gesichert.");
        var pick = new ComboBox { Width = 190, VerticalAlignment = VerticalAlignment.Center };
        foreach (var b in backups) pick.Items.Add(new ComboBoxItem { Content = Path.GetFileNameWithoutExtension(b).Replace("settings-", ""), Tag = b });
        pick.SelectedIndex = 0;
        var load = Btn("Laden", () =>
        {
            if (pick.SelectedItem is not ComboBoxItem { Tag: string file }) return;
            if (GlassDesk.App.Windows.MacAlert.Ask(this, Loc.T("Sicherung laden?"), Loc.T("GlassDesk übernimmt diesen Stand und startet neu. Der aktuelle Stand wird vorher gesichert."), Loc.T("Laden"), Loc.T("Abbrechen")))
                App.RestoreSettings(file);
        });
        load.Margin = new Thickness(8, 0, 0, 0);
        return Row("Sicherung", new StackPanel { Orientation = Orientation.Horizontal, Children = { pick, load } }, "Wird jeden Tag automatisch angelegt – nichts davon wird gelöscht.");
    }

    /// <summary>Nur auf dem Laptop sichtbar: Akku und Energie. Geschaltet wird in Windows selbst.</summary>
    private void BatteryPage()
    {
        if (!PowerInfo.HasBattery)
        {
            _content.Children.Add(Group(Row("Akku", Value("Kein Akku gefunden"), "Unter Allgemein → Gerät kannst du auf „PC“ umstellen.")));
            return;
        }
        var (level, charging, left) = PowerInfo.Read();
        _content.Children.Add(Group(
            Row("Ladestand", Value($"{level * 100:0} %")),
            Row("Stromquelle", Value(charging ? "Netzteil" : "Akku")),
            Row("Restlaufzeit", Value(left is { } t ? $"{(int)t.TotalHours}:{t.Minutes:00} h" : charging ? "Wird geladen" : "Wird berechnet …"))));
        _content.Children.Add(Group(
            Row("Energiesparmodus", Btn("Öffnen", () => ShellActions.Launch("ms-settings:batterysaver")), "Wird in den Windows-Einstellungen geschaltet."),
            Row("Energie & Akku", Btn("Öffnen", () => ShellActions.Launch("ms-settings:powersleep")), "Bildschirm aus, Standby und Energiemodus.")));
    }

    private void About() => _content.Children.Add(Group(
        Row("Name", Value("GlassDesk")),
        Row("Version", Value(App.DisplayVersion)),
        Row("Copyright", Value("© 2026 Avand"), "PolyForm Noncommercial License 1.0.0 – kostenlos nutzen und ändern erlaubt, verkaufen nicht."),
        Row("Projektseite", Btn("GitHub öffnen", () => ShellActions.Launch("https://github.com/avand269-collab/GlassDesk"))),
        Row("Monitore", Value(Monitors.All().Count.ToString())),
        Row("Design-Galerie", Btn("Öffnen", Application.OpenGallery), "Alle Bausteine des Designs auf einen Blick."),
        Row("Protokolle", Btn("Log-Ordner öffnen", () => ShellActions.Launch(AppPaths.LogDir)))));

    private void Login()
    {
        var st = App.Settings.Startup;
        bool on = st.StartWithWindows == true;
        _content.Children.Add(Group(Row("Mit Windows starten", Toggle(on, v =>
        {
            st.StartWithWindows = v;
            try { App.SetAutostart(v); }
            catch (Exception ex) { MacAlert.Show(this, "Autostart", ex.Message, AlertKind.Warning); }
            Save();
            Render("login");
        }), "Nach dem Anmelden bei Windows startet GlassDesk direkt im macOS-Design.")));
        if (!on) return;

        var delayText = new TextBlock { Text = $"{st.DelaySeconds} s", Width = 36, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Right, Margin = new Thickness(0, 0, 8, 0) };
        var delay = SliderFor(0, 30, st.DelaySeconds, v => { st.DelaySeconds = (int)Math.Round(v); delayText.Text = $"{st.DelaySeconds} s"; Save(); }, 160);
        _content.Children.Add(Group(
            Row("Sicherer Start", Toggle(st.SafeStart, v => { st.SafeStart = v; Save(); Render("login"); }),
                "Im abgesicherten Modus von Windows oder wenn die letzten zwei Starts nicht fertig geworden sind, lädt GlassDesk nur das Symbol im Infobereich – Windows bleibt dann ganz normal."),
            Row("Wartezeit beim Start", new StackPanel { Orientation = Orientation.Horizontal, Children = { delayText, delay } },
                "0 s = sofort nach dem Anmelden. Die Sicherheitsprüfung selbst dauert nur Millisekunden. Shift gedrückt halten = abgesicherter Start.")));
        if (!st.SafeStart) delay.IsEnabled = false;

        bool weInstalled = WallpaperEngine.IsInstalled;
        var weToggle = Toggle(st.StartWallpaperEngine, v =>
        {
            st.StartWallpaperEngine = v;
            if (v && App.Settings.Desktop.WallpaperSource != "WallpaperEngine")
            {
                App.Settings.Desktop.WallpaperSource = "WallpaperEngine"; // sonst wäre der Hintergrund gar nicht zu sehen
                WallpaperService.Invalidate();
                ShellHost.Current?.Rebuild();
            }
            Save();
            Render("login");
        });
        weToggle.IsEnabled = weInstalled;
        _content.Children.Add(Group(Row("Wallpaper Engine mitstarten", weToggle,
            weInstalled ? "Startet Wallpaper Engine vor GlassDesk, damit der bewegte Hintergrund gleich im macOS-Design da ist."
                        : "Wallpaper Engine ist nicht installiert.")));
    }

    private void Recovery() => _content.Children.Add(Group(
        Row("Not-Aus", new TextBlock { Text = "Strg + Alt + Shift + Q", FontWeight = FontWeights.SemiBold }, "Beendet GlassDesk sofort und holt die Windows-Taskleiste zurück."),
        Row("Alles zurücksetzen", Btn("Wiederherstellung öffnen …", Application.OpenRecovery), "Stellt alles auf den Zustand vor GlassDesk zurück. Normales Beenden macht das automatisch.")));

    /// <summary>Alles, was man abschalten kann – jede abgeschaltete Funktion spart Speicher.</summary>
    private void Features()
    {
        var f = App.Settings.Features;
        var sh = App.Settings.Shell;
        void Rebuild() { Save(); RebuildShellSoon(); }
        _content.Children.Add(Group(
            Row("Spotlight-Lupe auf dem Schreibtisch", Toggle(f.DesktopSearchBar, on => { f.DesktopSearchBar = on; Rebuild(); }), "Klick auf die Lupe zieht die Suche auf."),
            Row("Explore 26 ersetzt den Explorer", Toggle(f.FinderReplacesExplorer, on => { if (on) FileManagerSwitch.ToExplore26(openIfNone: false); else { f.FinderReplacesExplorer = false; Save(); } }), "Aus = GlassDesk öffnet Ordner im normalen Windows Explorer. Umschalten geht auch per Knopf in Explore 26 oder in der Menüleiste. Papierkorb und Systemsteuerung bleiben immer im Explorer."),
            Row("Fenster-Vorschau im Dock", Toggle(f.WindowPreviews, on => { f.WindowPreviews = on; Save(); }), "Zeigt beim Überfahren alle Fenster einer App."),
            Row("Maus schütteln zum Finden", Toggle(f.ShakeToFindCursor, on => { f.ShakeToFindCursor = on; Save(); ShellHost.Current?.UpdateFeatures(); }), "Pausiert im Vollbild."),
            Row("Programme unter der Menüleiste halten", Toggle(f.KeepWindowsBelowMenuBar, on => { f.KeepWindowsBelowMenuBar = on; Save(); })),
            Row("Strg+Esc zeigt Dock und Menüleiste", Toggle(sh.CtrlEscShowsShell, on => { sh.CtrlEscShowsShell = on; Save(); }), "Die Win-Taste zeigt weiterhin nur die Windows-Taskleiste."),
            Row("Sekundenzeiger der Uhren", Toggle(f.ClockSeconds, on => { f.ClockSeconds = on; Rebuild(); }), "Aus = weniger Rechenarbeit.")));
        _content.Children.Add(Section("Spiele und Anti-Cheat"));
        _content.Children.Add(Group(Row("So arbeitet GlassDesk", null,
            "GlassDesk lädt keinen Code in andere Programme, nutzt keine Tastatur- oder Maus-Hooks, keinen Treiber und liest keinen fremden Speicher. Im Vollbild ruhen Dock, Menüleiste, Widgets und Maus-Effekt. Eine Garantie für jedes Anti-Cheat-System gibt es nicht; im Zweifel GlassDesk vor dem Spiel beenden.")));
    }

    private void Appearance()
    {
        var a = App.Settings.Appearance;
        var dots = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var option in AccentPalette.All)
        {
            var dot = new RadioButton { Style = (Style)FindResource("AccentDot"), GroupName = "accent", Tag = ThemeManager.Frozen(option.For(ThemeManager.IsDark)), ToolTip = option.DisplayName, IsChecked = option.Name == a.Accent };
            var name = option.Name;
            dot.Checked += (_, _) => { if (a.Accent == name) return; a.Accent = name; Save(); Dispatcher.BeginInvoke(() => ThemeManager.SetAccent(name)); };
            dots.Children.Add(dot);
        }
        _content.Children.Add(Group(
            Row("Erscheinungsbild", Segmented([("Hell", "Light"), ("Dunkel", "Dark"), ("Automatisch", "System")], a.Theme.ToString(), t => { a.Theme = Enum.Parse<ThemeMode>(t); Save(); ThemeManager.SetMode(a.Theme); })),
            Row("Akzentfarbe", dots)));
        _content.Children.Add(Section("Liquid Glass"));
        _content.Children.Add(Group(
            Row("Liquid Glass", Toggle(a.LiquidGlass, on => { a.LiquidGlass = on; Save(); ThemeManager.SetLiquidGlass(on, a.LiquidStrength); WallpaperService.Invalidate(); ShellHost.Current?.RefreshDesktops(); }), "Klares Glas mit Lichtbrechung und leuchtenden Kanten."),
            Row("Stärke", SliderFor(0.3, 1.5, a.LiquidStrength, v => { a.LiquidStrength = Math.Round(v, 2); Save(); ThemeManager.SetLiquidGlass(a.LiquidGlass, v); })),
            Row("Glas", Segmented([("Klar", "Blur"), ("Acryl", "Acrylic"), ("Deckend", "Solid")], a.Material == GlassMaterial.SystemAcrylic ? "Acrylic" : a.Material.ToString(), m => { a.Material = Enum.Parse<GlassMaterial>(m); Save(); if (!a.ReduceTransparency) ThemeManager.SetMaterial(a.Material); })),
            Row("Glas-Tönung", SliderFor(0.2, 2, a.TintFactor, v => { a.TintFactor = Math.Round(v, 2); Save(); ThemeManager.SetTintFactor(v); }), "Links durchsichtiger, rechts kräftiger."),
            Row("Transparenz reduzieren", Toggle(a.ReduceTransparency, on => { a.ReduceTransparency = on; Save(); ThemeManager.SetMaterial(on ? GlassMaterial.Solid : a.Material); }))));
        _content.Children.Add(Section("Bewegung und Zeiger"));
        _content.Children.Add(Group(
            Row("Animationen", Toggle(a.Animations, on => { a.Animations = on; Motion.Enabled = on; Save(); }), "Dock-Vergrößerung, Einblenden, Federn."),
            Row("Schwarzer Mauszeiger (Mac-Stil)", Toggle(CursorTheme.IsActive(), on =>
            {
                a.MacCursor = on; Save();
                var (ok, msg) = on ? CursorTheme.Apply() : CursorTheme.Restore();
                if (!ok) MacAlert.Show(this, "Mauszeiger", msg, AlertKind.Warning);
                Render("appearance");
            }), "Beim Ausschalten kommt dein vorheriger Windows-Mauszeiger zurück.")));
    }

    private void Wallpapers()
    {
        var desk = App.Settings.Desktop;
        void SetSource(string source)
        {
            if (desk.WallpaperSource == source) return;
            desk.WallpaperSource = source;
            Save();
            WallpaperService.Invalidate();
            ShellHost.Current?.Rebuild();
        }
        string status = !WallpaperEngine.IsInstalled ? "Wallpaper Engine ist nicht installiert."
            : !WallpaperEngine.IsRunning ? "Wallpaper Engine läuft gerade nicht – starte es, dann wird sein Hintergrund angezeigt."
            : "Der bewegte Hintergrund von Wallpaper Engine scheint durch. Die Glasflächen nehmen dessen Farben an.";
        _content.Children.Add(Group(
            Row("Quelle", Segmented([("GlassDesk-Bilder", "GlassDesk"), ("Wallpaper Engine", "WallpaperEngine")], desk.WallpaperSource, v => { SetSource(v); Render("wallpaper"); }),
                desk.WallpaperSource == "WallpaperEngine" ? status : "Ein eigenes Bild aus deinen Ordnern.")));
        if (desk.WallpaperSource == "WallpaperEngine" && WallpaperEngine.IsRunning)
        {
            _content.Children.Add(Group(Row("Hintergrund wechseln", Btn("Wallpaper Engine öffnen", () =>
            {
                var exe = WallpaperEngine.InstallDir() is { } dir ? Path.Combine(dir, Environment.Is64BitOperatingSystem ? "wallpaper64.exe" : "wallpaper32.exe") : null;
                if (exe is not null && File.Exists(exe)) ShellActions.Launch(exe);
            }), "Wähle das Bild in Wallpaper Engine – GlassDesk passt sich automatisch an.")));
            var restore = Btn("Original zurückholen", async () =>
            {
                desk.LockScreenFromWallpaperEngine = false; Save();
                var err = await LockScreenService.RestoreAsync();
                MacAlert.Show(this, "Sperrbildschirm", err ?? "Das vorherige Bild ist wieder eingestellt.", err is null ? AlertKind.Info : AlertKind.Warning);
                Render("wallpaper");
            });
            restore.IsEnabled = LockScreenService.HasOriginal;
            _content.Children.Add(Group(
                Row("Auch als Sperrbildschirm", Toggle(desk.LockScreenFromWallpaperEngine, async on =>
                {
                    desk.LockScreenFromWallpaperEngine = on; Save();
                    if (on && await LockScreenService.ApplyWallpaperEngineAsync() is { } err) MacAlert.Show(this, "Sperrbildschirm", err, AlertKind.Warning);
                    Render("wallpaper");
                }), "Das Bild vom Hauptmonitor erscheint beim Einschalten des PCs auf dem Windows-Sperrbildschirm (als Standbild). Wechselst du in Wallpaper Engine, zieht es mit."),
                Row("Sperrbildschirm vorher", restore, "Das ursprüngliche Bild wurde beim ersten Mal gesichert.")));
            return;
        }
        var current = WallpaperService.ResolvePath(App.Settings.Desktop);
        var wrap = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
        FrameworkElement Card(string title, ImageSource? image, bool selected, Action pick)
        {
            var frame = new Border { Width = 168, Height = 100, CornerRadius = new CornerRadius(10), ClipToBounds = true, BorderThickness = new Thickness(3), Child = new Image { Source = image, Stretch = Stretch.UniformToFill } };
            frame.SetResourceReference(Border.BorderBrushProperty, selected ? "AccentBrush" : "SeparatorBrush");
            var card = new StackPanel { Margin = new Thickness(0, 0, 14, 14), Cursor = Cursors.Hand, Children = { frame, new TextBlock { Text = title, Style = (Style)FindResource("CaptionText"), Margin = new Thickness(4, 4, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 168 } } };
            card.MouseLeftButtonUp += (_, _) => { SetSource("GlassDesk"); pick(); Render("wallpaper"); };
            return card;
        }
        foreach (var file in WallpaperService.AvailableWallpapers().Take(40))
        {
            var f = file;
            wrap.Children.Add(Card(WallpaperService.DisplayName(file), IconService.LoadImageFile(file, 336), string.Equals(file, current, StringComparison.OrdinalIgnoreCase), () => WallpaperService.SetWallpaper(f)));
        }
        _content.Children.Add(wrap);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        var choose = Btn("Bild auswählen …", () =>
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Hintergrundbild auswählen", Filter = "Bilder|*.jpg;*.jpeg;*.png;*.bmp;*.webp;*.tif;*.tiff;*.heic|Alle Dateien|*.*" };
            if (dlg.ShowDialog(this) == true) { WallpaperService.SetWallpaper(dlg.FileName); Render("wallpaper"); }
        }, accent: true);
        choose.Margin = new Thickness(0);
        buttons.Children.Add(choose);
        buttons.Children.Add(Btn("Hintergrund-Ordner öffnen", () =>
        {
            var dir = Path.Combine(AppPaths.UserAssetsDir, "wallpapers");
            Directory.CreateDirectory(dir);
            ShellActions.Launch(dir);
        }));
        _content.Children.Add(buttons);
    }

    private void DockPage()
    {
        var d = App.Settings.Dock;
        var sh = App.Settings.Shell;
        var desk = App.Settings.Desktop;
        var monitors = Monitors.All();
        var options = monitors.Select((m, i) => ($"{(m.IsPrimary ? "Hauptmonitor" : $"Monitor {i + 1}")} ({m.Width}×{m.Height})", i.ToString())).ToList();
        var monitor = new PickerButton(options, Math.Clamp(sh.DockMonitor, 0, monitors.Count - 1).ToString(), v => { sh.DockMonitor = int.Parse(v); Save(); RebuildShellSoon(); });

        _content.Children.Add(Section("Dock"));
        _content.Children.Add(Group(
            Row("Größe", SliderFor(36, 72, Math.Min(d.IconSize, 72), v => { d.IconSize = Math.Round(v); Save(); RebuildShellSoon(); })),
            Row("Vergrößerung", Toggle(d.Magnification, on => { d.Magnification = on; Save(); RebuildShellSoon(); })),
            Row("Stärke der Vergrößerung", SliderFor(1.05, DockWindow.MaxMagnification, Math.Clamp(d.MagnifiedSize / d.IconSize, 1.05, DockWindow.MaxMagnification), v => { d.MagnifiedSize = Math.Round(d.IconSize * v); Save(); RebuildShellSoon(); }), "Höchstens das 1,5-Fache."),
            Row("Lange Leiste", Toggle(d.LongBar, on => { d.LongBar = on; Save(); RebuildShellSoon(); })),
            Row("App-Symbole", Segmented([("Wie die App", "Original"), ("Angepasst", "Angepasst"), ("macOS-Kacheln", "Kacheln")], d.IconStyle, v =>
            {
                d.IconStyle = v; IconArt.Style = v; Save();
                IconService.ReloadAssets(); ShellHost.Current?.Rebuild();
            }), "„Wie die App“ zeigt jedes Symbol unverändert, „Angepasst“ schneidet nur Ränder ab, „macOS-Kacheln“ setzt alle Logos auf runde Kacheln."),
            Row("Punkte unter geöffneten Apps", Toggle(d.ShowRunningIndicators, on => { d.ShowRunningIndicators = on; Save(); ShellHost.Current?.RefreshDock(); })),
            Row("Dock auf Monitor", monitor),
            Row("Dock zurücksetzen", Btn("Zurücksetzen", () => { d.Pinned = null; d.HiddenWindowsPins.Clear(); Save(); ShellHost.Current?.RefreshDock(); }), "Zeigt wieder alle in Windows angehefteten Apps.")));

        _content.Children.Add(Section("Symbole auf dem Schreibtisch"));
        var rows = new List<UIElement> { Row("Symbole anzeigen", Toggle(desk.ShowIcons, on => { desk.ShowIcons = on; Save(); ShellHost.Current?.RefreshDesktops(); })) };
        rows.AddRange(DesktopOptionsUi.Rows(this).Select(r => (UIElement)Row(r.Label, r.Control)));
        _content.Children.Add(Group(rows.ToArray()));

        if (desk.HiddenItems.Count > 0)
        {
            _content.Children.Add(Section("Vom Schreibtisch entfernt"));
            _content.Children.Add(Group(desk.HiddenItems.ToList().Select(path => (UIElement)Row(Path.GetFileName(path.TrimEnd('\\')), Btn("Wieder anzeigen", () =>
            {
                desk.HiddenItems.Remove(path); Save(); ShellHost.Current?.RefreshDesktopIcons(); Render("dock");
            }), path)).ToArray()));
        }

        _content.Children.Add(Section("Menüleiste"));
        _content.Children.Add(Group(
            Row("Menüleiste auf allen Monitoren", Toggle(sh.ShowMenuBarOnAllMonitors, on => { sh.ShowMenuBarOnAllMonitors = on; Save(); RebuildShellSoon(); })),
            Row("Windows-Taskleiste ausblenden", Toggle(sh.HideTaskbar, on =>
            {
                sh.HideTaskbar = on; Save();
                if (ShellHost.Current is { } host) { if (on) host.Taskbar.Hide(); else host.Taskbar.Restore(); }
            }), "Beim Beenden von GlassDesk kommt sie immer zurück.")));
    }

    private void IslandPage()
    {
        var s = App.Settings.Island;
        _content.Children.Add(Group(
            Row("Dynamic Island anzeigen", Toggle(s.Enabled, on => { s.Enabled = on; IslandChanged(); }), "Auch per Rechtsklick auf die Insel oder in der Menüleiste unter „Darstellung“ abschaltbar."),
            Row("Form", Segmented([("Notch", "Notch"), ("Insel", "Island")], s.Style, v => { s.Style = v; IslandChanged(); }), "Notch hängt am oberen Rand, die Insel schwebt."),
            Row("Material", Segmented([("Schwarz", "Black"), ("Glas", "Glass")], s.Glass ? "Glass" : "Black", v => { s.Glass = v == "Glass"; IslandChanged(); })),
            Row("Breite", SliderFor(110, 320, s.Width, v => { s.Width = Math.Round(v); IslandChanged(); })),
            Row("Höhe", SliderFor(22, 38, s.Height, v => { s.Height = Math.Round(v); IslandChanged(); })),
            Row("Beim Überfahren aufklappen", Toggle(s.ExpandOnHover, on => { s.ExpandOnHover = on; IslandChanged(); }), "Sonst öffnet sie sich per Klick.")));
        _content.Children.Add(Section("Inhalte"));
        _content.Children.Add(Group(
            Row("Musik und Videos", Toggle(s.ShowMedia, on => { s.ShowMedia = on; IslandChanged(); }), "Titel, Cover und Steuerung."),
            Row("Lautstärke", Toggle(s.ShowVolume, on => { s.ShowVolume = on; IslandChanged(); })),
            Row("Termine", Toggle(s.ShowCalendar, on => { s.ShowCalendar = on; IslandChanged(); }), "Kündigt Termine 15 Minuten vorher an."),
            Row("GlassDesk-Mitteilungen", Toggle(s.ShowNotifications, on => { s.ShowNotifications = on; IslandChanged(); })),
            Row("Uhrzeit im Ruhezustand", Toggle(s.ShowClockWhenIdle, on => { s.ShowClockWhenIdle = on; IslandChanged(); }))));
    }

    private void WidgetsPage()
    {
        var w = App.Settings.Widgets;
        var desk = App.Settings.Desktop;
        _content.Children.Add(Group(
            Row("Widgets auf dem Schreibtisch", Toggle(desk.ShowWidgets, on => { desk.ShowWidgets = on; Save(); ShellHost.Current?.RefreshDesktops(); })),
            Row("Widgets hinzufügen oder entfernen", Btn("Widgets bearbeiten …", () => { if (ShellHost.Current?.PrimaryDesktop is { } d) WidgetGalleryWindow.ShowFor(d); }, accent: true), "Oder Rechtsklick auf den Schreibtisch.")));
        var city = new TextBox { Width = 190, Text = w.WeatherCity ?? "", Tag = "z. B. Berlin" };
        var status = new TextBlock { Style = (Style)FindResource("CaptionText"), TextWrapping = TextWrapping.Wrap };
        status.Text = Loc.T(w.WeatherLatitude is null ? "Kein Ort gewählt – es werden keine Wetterdaten abgefragt." : $"Aktuell: {w.WeatherCity}");
        var apply = Btn("Übernehmen", async () =>
        {
            var q = city.Text.Trim();
            if (q.Length == 0) return;
            status.Text = Loc.T("Suche Ort …");
            try
            {
                var found = await WeatherService.GeocodeAsync(q);
                if (found is null) { status.Text = $"„{q}“ wurde nicht gefunden."; return; }
                w.WeatherCity = found.Value.name;
                w.WeatherLatitude = found.Value.lat;
                w.WeatherLongitude = found.Value.lon;
                Save();
                WeatherService.Invalidate();
                status.Text = Loc.T($"Gespeichert: {found.Value.name}");
                RebuildShellSoon();
            }
            catch (Exception ex) { status.Text = "Keine Verbindung zum Wetterdienst: " + ex.Message; }
        }, accent: true);
        var remove = Btn("Entfernen", () =>
        {
            w.WeatherCity = null; w.WeatherLatitude = null; w.WeatherLongitude = null; Save();
            WeatherService.Invalidate(); RebuildShellSoon(); Render("widgets");
        });
        _content.Children.Add(Section("Wetter"));
        _content.Children.Add(Group(
            Row("Ort", new StackPanel { Orientation = Orientation.Horizontal, Children = { city, apply, remove } }, "Daten kommen kostenlos von Open-Meteo. Es wird nur der gewählte Ort übertragen."),
            Row("Status", status)));
    }

    private void Keyboard()
    {
        var sh = App.Settings.Shell;
        _content.Children.Add(Group(
            Row("Dock und Menüleiste zeigen", Toggle(sh.WinAltSpaceShowsShell, on => { sh.WinAltSpaceShowsShell = on; Save(); Application.RegisterShellHotkey(); Render("keyboard"); }),
                "Win + Alt + Leertaste – auch im Vollbild. Win + Leertaste allein gehört Windows (Tastatursprache)." + (sh.WinAltSpaceShowsShell && !Application.ShellHotkeyActive ? " Gerade von einem anderen Programm belegt." : "")),
            Row("Spotlight öffnen", Segmented([("Alt + Leertaste", "Alt+Space"), ("Strg + Leertaste", "Ctrl+Space")], sh.SpotlightHotkey, k => { sh.SpotlightHotkey = k; Save(); Application.RegisterSpotlightHotkey(); Render("keyboard"); }), $"Aktiv: {Application.SpotlightHotkeyInUse}"),
            Row("Dock und Menüleiste zeigen", Value("Strg + Esc")),
            Row("Nur Windows-Taskleiste und Start", Value("Win")),
            Row("Symbolgröße auf dem Schreibtisch", Value("Strg + Mausrad")),
            Row("Not-Aus (GlassDesk beenden)", new TextBlock { Text = "Strg + Alt + Shift + Q", FontWeight = FontWeights.SemiBold })));
        _content.Children.Add(Section("Explore 26"));
        _content.Children.Add(Group(
            Row("Neues Fenster · Neuer Ordner", Value("Strg+N · Strg+Shift+N")),
            Row("Symbole · Liste · Spalten · Galerie", Value("Strg+1 · 2 · 3 · 4")),
            Row("Umbenennen · Duplizieren · Informationen", Value("F2 · Strg+D · Strg+I")),
            Row("In den Papierkorb", Value("Entf  (mit Rückfrage)")),
            Row("Ausgeblendete Dateien · Vorschau", Value("Strg+Shift+. · Strg+Shift+P")),
            Row("Zurück · Vorwärts · Übergeordneter Ordner", Value("Alt+← · Alt+→ · Alt+↑"))));
    }

    private void Icons()
    {
        var dir = Path.Combine(AppPaths.UserAssetsDir, "icons");
        _content.Children.Add(Group(
            Row("Eigene Icons", Value($"{IconService.AssetCount} Datei(en) gefunden"), dir),
            Row("Ordner öffnen", Btn("Icon-Ordner öffnen", () => { Directory.CreateDirectory(dir); ShellActions.Launch(dir); }, accent: true)),
            Row("Neu einlesen", Btn("Jetzt neu laden", () => { IconService.ReloadAssets(); ShellHost.Current?.Rebuild(); Render("icons"); }), "Passiert auch automatisch.")));
        _content.Children.Add(Section("Dateinamen (werden automatisch zugeordnet)"));
        _content.Children.Add(Group(
            Row("Automatisch erkannt", Value("Alle Bilder aus „Apple icons\\Icons“")),
            Row("Explore 26", Value("Explore26.png")),
            Row("Start-Taste im Dock", Value("Finder.png")),
            Row("Kalender", Value("Kalender.png")),
            Row("Windows-Einstellungen", Value("Settings.png")),
            Row("Papierkorb leer / voll", Value("Trash.png  /  Trash Full.png")),
            Row("Symbol links in der Menüleiste", Value("Menu Logo.png  (transparent, wird weiß)")),
            Row("Ordner (überall)", Value("Folder.png")),
            Row("Jedes andere Programm", Value("Name der .exe, z. B. Chrome.png"))));
    }

    /// <summary>Wie die Mac-Seite "Datenschutz & Sicherheit": jede Berechtigung einzeln an- und abschaltbar.</summary>
    private void PrivacyPage()
    {
        var f = App.Settings.Features;
        var island = App.Settings.Island;
        var w = App.Settings.Widgets;
        _content.Children.Add(Group(
            Row("Musik und Videos", Toggle(island.ShowMedia && f.NowPlayingWidget, on => { island.ShowMedia = on; f.NowPlayingWidget = on; Save(); RebuildShellSoon(); }),
                "Titel, Cover und Steuerung der gerade spielenden App (über die Windows-Mediensteuerung)."),
            Row("Lautstärke", Toggle(island.ShowVolume, on => { island.ShowVolume = on; IslandChanged(); }), "Damit die Dynamic Island Lautstärke-Änderungen zeigen kann."),
            Row("Standort fürs Wetter", Btn(w.WeatherCity ?? "Kein Ort", () => Navigate("widgets")), "Nur die Stadt, die du selbst eingibst. Kein GPS."),
            Row("Programme unter der Menüleiste halten", Toggle(f.KeepWindowsBelowMenuBar, on => { f.KeepWindowsBelowMenuBar = on; Save(); }), "Rutscht ein Fenster hinter die Menüleiste, wird es darunter geschoben.")));
        _content.Children.Add(Section("Nicht möglich"));
        _content.Children.Add(Group(
            Row("Mitteilungen anderer Apps", Value("Gesperrt von Windows"),
                "Windows gibt Mitteilungen von WhatsApp, Chrome usw. nur an Apps aus dem Microsoft Store heraus. GlassDesk ist keine Store-App und darf sie deshalb nicht lesen – auch nicht mit deiner Erlaubnis. Win+N zeigt sie."),
            Row("Speichern-Fenster anderer Programme", Value("Gesperrt"),
                "Den Speichern-Dialog in anderen Programmen zeigt das jeweilige Programm selbst an. Ihn zu ersetzen ginge nur, indem man Code in fremde Programme einschleust – das würde Anti-Cheat auslösen und wird bewusst nicht gemacht.")));
        _content.Children.Add(Section("Deine Daten"));
        _content.Children.Add(Group(
            Row("Kalender, Einstellungen, Widgets", Value("Nur auf diesem PC"), "Gespeichert unter %AppData%\\GlassDesk. Es wird nichts hochgeladen.")));
    }

    private void MemoryPage()
    {
        var f = App.Settings.Features;
        var used = Value("");
        var priv = Value("");
        _memoryTick = () =>
        {
            var (working, own) = MemoryService.Usage();
            used.Text = $"{working:0} MB";
            priv.Text = $"{own:0} MB";
        };
        _memoryTick();
        _memory.Start();
        _content.Children.Add(Group(
            Row("Im Arbeitsspeicher", used, "Dieser Wert entspricht dem Task-Manager (Spalte Arbeitsspeicher)."),
            Row("Zugesagte Reserve", priv, "Von Windows nur vorgemerkt, nicht belegt. Andere Programme können diesen Platz trotzdem nutzen."),
            Row("Ungenutzten Speicher freigeben", Btn("Jetzt freigeben", () => { MemoryService.ReleaseNow(); _memoryTick?.Invoke(); }, accent: true))));
        _content.Children.Add(Section("Speichermodus"));
        _content.Children.Add(Group(
            Row("Modus", Segmented([("Auto", "Auto"), ("Leistung", "Leistung"), ("Ausgewogen", "Ausgewogen"), ("Sparsam", "Sparsam")], f.MemoryMode, m => { f.MemoryMode = m; Save(); Render("memory"); }),
                $"Dein PC hat {MemoryService.TotalRamGb:0} GB RAM. Aktiv: {MemoryService.EffectiveMode}. Auto nutzt bis 16 GB den Sparmodus."),
            Row("Was Sparsam macht", Value(""), "Effekte bleiben an. Gespart wird nur dort, wo man es nicht sieht: weniger Dateisymbole im Speicher, der Schreibtisch schläft hinter maximierten Fenstern und nach 90 Sekunden Leerlauf wird aufgeräumt.")));
        _content.Children.Add(Section("Automatisch sparen"));
        _content.Children.Add(Group(
            Row("Im Vollbild schlafen legen", Toggle(f.SleepInFullscreen, on => { f.SleepInFullscreen = on; Save(); }), "Widgets und Desktop-Symbole werden entladen, solange ein Spiel oder Video den Bildschirm füllt."),
            Row("Geschlossene Fenster aufräumen", Toggle(f.ReleaseIdleMemory, on => { f.ReleaseIdleMemory = on; Save(); }), "Gibt Dateisymbole und Programmlisten kurz danach wieder frei.")));
    }
}
