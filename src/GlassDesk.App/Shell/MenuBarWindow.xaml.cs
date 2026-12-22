using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using GlassDesk.App.Services;
using GlassDesk.Core;
using GlassDesk.Interop;

namespace GlassDesk.App.Shell;

/// <summary>Die Menüleiste oben: Logo-Menü, Menüs des aktiven Programms, Status und Uhr.</summary>
public partial class MenuBarWindow : ShellWindow
{
    public const double BarHeight = 26;
    private static readonly string[] Days = Loc.English ? ["Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat"] : ["So.", "Mo.", "Di.", "Mi.", "Do.", "Fr.", "Sa."];
    private static readonly string[] Months = Loc.English ? ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"] : ["Jan.", "Feb.", "März", "Apr.", "Mai", "Juni", "Juli", "Aug.", "Sept.", "Okt.", "Nov.", "Dez."];

    private readonly ShellHost _host;
    private readonly DispatcherTimer _clock = new();
    private AppBar? _appBar;
    private MenuItem? _appMenu;
    private MenuItem? _windowMenu;

    public MenuBarWindow(ShellHost host, MonitorInfo monitor) : base(monitor)
    {
        _host = host;
        NoActivate = true; // wie auf dem Mac: die Menüleiste nimmt dem aktiven Programm nicht den Fokus
        InitializeComponent();
        BuildMenus();
        _clock.Tick += (_, _) => UpdateClock();
        UpdateClock();
        UpdateNetwork();
        NetworkChange.NetworkAddressChanged += OnNetworkChanged;
        NetworkChange.NetworkAvailabilityChanged += OnNetworkChanged;
        _host.ActiveAppChanged += UpdateAppMenu;
        Closed += (_, _) =>
        {
            _clock.Stop();
            NetworkChange.NetworkAddressChanged -= OnNetworkChanged;
            NetworkChange.NetworkAvailabilityChanged -= OnNetworkChanged;
            _host.ActiveAppChanged -= UpdateAppMenu;
            _appBar?.Dispose();
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _appBar = new AppBar(Handle, AppBarEdge.Top);
        Reserve();
    }

    private void Reserve()
    {
        int px = (int)Math.Round(BarHeight * Monitor.DpiScale);
        var rect = _appBar?.IsRegistered == true ? _appBar.Reserve(Monitor.Bounds, px) : default;
        if (rect.Right == rect.Left) rect = new Native.RECT { Left = Monitor.Bounds.Left, Top = Monitor.Bounds.Top, Right = Monitor.Bounds.Right, Bottom = Monitor.Bounds.Top + px };
        Place(rect, Win.HWND_TOPMOST);
    }

    protected override nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (_appBar is not null && msg == _appBar.CallbackMessage)
        {
            if ((int)wParam == AppBar.ABN_POSCHANGED) Reserve();
            handled = true; // Vollbild erkennt der ShellHost zuverlässig pro Monitor
        }
        return 0;
    }

    // ---------------- Menüs ----------------

    private static MenuItem Item(string header, Action action, string? gesture = null)
    {
        var mi = new MenuItem { Header = header, InputGestureText = gesture ?? string.Empty };
        mi.Click += (_, _) => action();
        return mi;
    }

    private MenuItem TopLevel(object header, bool bold = false)
    {
        var mi = new MenuItem { Header = header, Foreground = Brushes.White, FontWeight = bold ? FontWeights.Bold : FontWeights.Medium };
        LeftMenu.Items.Add(mi);
        return mi;
    }

    private void BuildMenus()
    {
        var app = (App)Application.Current;
        nint Target() => _host.ActiveWindow; // auch eigene Fenster: sonst träfe „Widerrufen“ das Programm dahinter

        // Logo-Menü
        var logo = TopLevel(BuildLogo());
        logo.Padding = new Thickness(0);
        logo.Items.Add(Item("Über diesen PC", () => ShellActions.Launch("ms-settings:about")));
        logo.Items.Add(new Separator());
        logo.Items.Add(Item("GlassDesk-Einstellungen …", app.OpenSettings));
        logo.Items.Add(Item("Einstellungen …", () => ShellActions.Launch("ms-settings:")));
        logo.Items.Add(new Separator());
        logo.Items.Add(Item("Sofort beenden …", () => ShellActions.Launch("taskmgr.exe"), "Strg+Shift+Esc"));
        logo.Items.Add(new Separator());
        logo.Items.Add(Item("Ruhezustand", ShellActions.Sleep));
        logo.Items.Add(Item("Neustart …", () => ShellActions.Power("restart")));
        logo.Items.Add(Item("Ausschalten …", () => ShellActions.Power("shutdown")));
        logo.Items.Add(new Separator());
        logo.Items.Add(Item("Bildschirm sperren", ShellActions.Lock, "Win+L"));
        logo.Items.Add(Item("Abmelden …", () => ShellActions.Power("logoff")));
        logo.Items.Add(new Separator());
        logo.Items.Add(Item("Wiederherstellung öffnen …", app.OpenRecovery));
        logo.Items.Add(Item("GlassDesk beenden", () => Application.Current.Shutdown(), "Strg+Alt+Shift+Q"));

        // Programm-Menü (fett, Name des aktiven Programms)
        _appMenu = TopLevel("Explore 26", bold: true);

        var file = TopLevel("Ablage");
        file.Items.Add(Item("Neues Explore-26-Fenster", () => Finder.FinderWindow.OpenNew(), "Strg+N"));
        file.Items.Add(Item("Neuer Ordner auf dem Schreibtisch", () => ShellActions.CreateFolder(DesktopWindow.UserDesktop), "Strg+Shift+N"));
        file.Items.Add(new Separator());
        file.Items.Add(Item("Fenster schließen", () => { var t = Target(); if (t != 0 && !_host.Desktops.Any(d => d.Handle == t) && _host.Tracker.KindOf(t) == ForegroundKind.App) Win.RequestClose(t); }, "Strg+W"));

        var edit = TopLevel("Bearbeiten");
        edit.Items.Add(Item("Widerrufen", () => ShellActions.SendToApp(Target(), ShellActions.VK_CONTROL, 0x5A), "Strg+Z"));
        edit.Items.Add(Item("Wiederholen", () => ShellActions.SendToApp(Target(), ShellActions.VK_CONTROL, 0x59), "Strg+Y"));
        edit.Items.Add(new Separator());
        edit.Items.Add(Item("Ausschneiden", () => ShellActions.SendToApp(Target(), ShellActions.VK_CONTROL, 0x58), "Strg+X"));
        edit.Items.Add(Item("Kopieren", () => ShellActions.SendToApp(Target(), ShellActions.VK_CONTROL, 0x43), "Strg+C"));
        edit.Items.Add(Item("Einsetzen", () => ShellActions.SendToApp(Target(), ShellActions.VK_CONTROL, 0x56), "Strg+V"));
        edit.Items.Add(Item("Alles auswählen", () => ShellActions.SendToApp(Target(), ShellActions.VK_CONTROL, 0x41), "Strg+A"));

        var view = TopLevel("Darstellung");
        view.Items.Add(Item("Vollbildmodus", () => ShellActions.SendToApp(Target(), ShellActions.VK_F11), "F11"));
        var icons = new MenuItem { Header = "Symbole auf dem Schreibtisch", IsCheckable = true };
        icons.Click += (_, _) => { App.Settings.Desktop.ShowIcons = icons.IsChecked; App.SaveSettings(); _host.RefreshDesktops(); };
        var widgets = new MenuItem { Header = "Widgets auf dem Schreibtisch", IsCheckable = true };
        widgets.Click += (_, _) => { App.Settings.Desktop.ShowWidgets = widgets.IsChecked; App.SaveSettings(); _host.RefreshDesktops(); };
        view.Items.Add(new Separator());
        view.Items.Add(icons);
        view.Items.Add(widgets);
        var island = new MenuItem { Header = "Dynamic Island", IsCheckable = true };
        island.Click += (_, _) => { App.Settings.Island.Enabled = island.IsChecked; App.SaveSettings(); _host.RefreshIsland(); };
        view.Items.Add(island);
        view.SubmenuOpened += (_, _) => { icons.IsChecked = App.Settings.Desktop.ShowIcons; widgets.IsChecked = App.Settings.Desktop.ShowWidgets; island.IsChecked = App.Settings.Island.Enabled; };

        _windowMenu = TopLevel("Fenster");
        _windowMenu.SubmenuOpened += (_, e) => { if (ReferenceEquals(e.OriginalSource, _windowMenu)) FillWindowMenu(); };
        _windowMenu.Items.Add(new MenuItem()); // Platzhalter, damit sich das Menü öffnen lässt

        var help = TopLevel("Hilfe");
        help.Items.Add(Item("Not-Aus: Strg+Alt+Shift+Q", () => { }));
        help.Items.Add(Item("Wiederherstellung öffnen …", app.OpenRecovery));
        help.Items.Add(Item("Log-Ordner öffnen", () => ShellActions.Launch(AppPaths.LogDir)));
        help.Items.Add(Item("Assets-Ordner öffnen", () => { System.IO.Directory.CreateDirectory(AppPaths.UserAssetsDir); ShellActions.Launch(AppPaths.UserAssetsDir); }));

        UpdateAppMenu();
    }

    private FrameworkElement BuildLogo()
    {
        if (IconService.FindAsset("glassdesk:logo") is { } asset && IconService.LoadImageFile(asset, 64) is { } img)
            return new Rectangle
            {
                Width = 15, Height = 15, Margin = new Thickness(4, 0, 4, 1), Fill = Brushes.White,
                OpacityMask = new ImageBrush(img) { Stretch = Stretch.Uniform },
            };

        // Eigenes GlassDesk-Zeichen (Glastropfen)
        return new Grid
        {
            Width = 16, Height = 16, Margin = new Thickness(4, 0, 4, 0),
            Children =
            {
                new Ellipse { Fill = Brushes.White },
                new Ellipse { Width = 7, Height = 7, Fill = new SolidColorBrush(Color.FromArgb(0x55, 0, 0, 0)), Margin = new Thickness(5, 2, 0, 5) },
            },
        };
    }

    private void UpdateAppMenu()
    {
        if (_appMenu is null) return;
        var name = _host.ActiveAppName;
        _appMenu.Header = name;
        _appMenu.Items.Clear();
        var exe = _host.ActiveExe;
        if (_host.ActiveIsDesktop || exe is null)
        {
            _appMenu.Items.Add(Item("Über GlassDesk", () => ((App)Application.Current).OpenSettings("about")));
            _appMenu.Items.Add(new Separator());
            _appMenu.Items.Add(Item("Einstellungen …", ((App)Application.Current).OpenSettings, "Strg+,"));
            _appMenu.Items.Add(new Separator());
            _appMenu.Items.Add(Item("Papierkorb öffnen", ShellActions.OpenRecycleBin));
            return;
        }
        if (AppCatalog.IsExplorer(exe))
        {
            _appMenu.Items.Add(Item("Zu Explore 26 wechseln", () => FileManagerSwitch.ToExplore26()));
            _appMenu.Items.Add(new Separator());
        }
        _appMenu.Items.Add(Item($"{name} ausblenden", () => { foreach (var w in _host.Tracker.WindowsOf(exe)) Win.Minimize(w.Hwnd); }, "Strg+H"));
        _appMenu.Items.Add(Item("Andere ausblenden", () =>
        {
            foreach (var w in _host.Tracker.Windows.Where(w => !string.Equals(w.ExePath, exe, StringComparison.OrdinalIgnoreCase))) Win.Minimize(w.Hwnd);
        }));
        _appMenu.Items.Add(Item("In Explore 26 zeigen", () => ShellActions.RevealInFinder(exe)));
        _appMenu.Items.Add(new Separator());
        _appMenu.Items.Add(Item($"{name} beenden", () => { foreach (var w in _host.Tracker.WindowsOf(exe)) Win.RequestClose(w.Hwnd); }, "Alt+F4"));
    }

    private void FillWindowMenu()
    {
        if (_windowMenu is null) return;
        _windowMenu.Items.Clear();
        var target = _host.Tracker.LastExternalForeground;
        bool has = target != 0 && Win.IsWindow(target) && !_host.ActiveIsDesktop;
        var min = Item("Im Dock ablegen", () => Win.Minimize(target), "Win+↓"); min.IsEnabled = has;
        var zoom = Item("Zoomen", () => Win.ToggleMaximize(target), "Win+↑"); zoom.IsEnabled = has;
        _windowMenu.Items.Add(min);
        _windowMenu.Items.Add(zoom);
        _windowMenu.Items.Add(new Separator());
        var windows = _host.ActiveExe is null ? _host.Tracker.Windows : _host.Tracker.WindowsOf(_host.ActiveExe).ToList();
        if (windows.Count == 0 || _host.ActiveIsDesktop) windows = _host.Tracker.Windows;
        foreach (var w in windows.Take(20))
        {
            var mi = new MenuItem { Header = w.Title.Length > 60 ? w.Title[..57] + "…" : w.Title, IsCheckable = false, IsChecked = w.Hwnd == target };
            var h = w.Hwnd;
            mi.Click += (_, _) => Win.Activate(h);
            _windowMenu.Items.Add(mi);
        }
        _windowMenu.Items.Add(new Separator());
        _windowMenu.Items.Add(Item("Alle nach vorne bringen", () =>
        {
            foreach (var w in windows.Reverse()) Win.Activate(w.Hwnd);
        }));
    }

    // ---------------- Status rechts ----------------

    private void UpdateClock()
    {
        var now = DateTime.Now;
        ClockText.Text = Loc.T(Loc.English ? $"{Days[(int)now.DayOfWeek]} {now.Day} {Months[now.Month - 1]}  {now:HH:mm}" : $"{Days[(int)now.DayOfWeek]} {now.Day}. {Months[now.Month - 1]}  {now:HH:mm}");
        ClockButton.ToolTip = Loc.T(now.ToString("dddd, d. MMMM yyyy", System.Globalization.CultureInfo.GetCultureInfo("de-DE")));
        UpdateBattery();
        // Genau zum Minutenwechsel wieder aufwachen – kein Dauer-Timer.
        _clock.Interval = TimeSpan.FromMilliseconds(60_000 - (now.Second * 1000 + now.Millisecond) + 20);
        _clock.Start();
    }

    /// <summary>Akku nur auf dem Laptop – wird mit der Uhr einmal pro Minute aktualisiert.</summary>
    private void UpdateBattery()
    {
        if (!App.IsLaptop || !PowerInfo.HasBattery) { BatteryButton.Visibility = Visibility.Collapsed; return; }
        var (level, charging, left) = PowerInfo.Read();
        BatteryButton.Visibility = Visibility.Visible;
        BatteryText.Text = $"{level * 100:0} %";
        BatteryGlyph.Text = PowerInfo.Glyph(level, charging);
        BatteryButton.ToolTip = Loc.T(charging ? "Wird geladen" : left is { } t ? $"Noch etwa {(int)t.TotalHours}:{t.Minutes:00} h" : "Akkubetrieb");
    }

    private void Battery_Click(object sender, RoutedEventArgs e) => ((App)Application.Current).OpenSettings("battery");

    private void OnNetworkChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(UpdateNetwork);

    private static readonly string[] VirtualMarkers = ["virtual", "vmware", "hyper-v", "loopback", "bluetooth", "tap-", "wan miniport", "pseudo"];

    private void UpdateNetwork()
    {
        try
        {
            var up = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up)
                .Where(n => n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
                .Where(n => !VirtualMarkers.Any(m => n.Description.Contains(m, StringComparison.OrdinalIgnoreCase)))
                .Where(n => n.GetIPProperties().GatewayAddresses.Count > 0)
                .ToList();
            var wifi = up.FirstOrDefault(n => n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211);
            var wired = up.FirstOrDefault(n => n.NetworkInterfaceType != NetworkInterfaceType.Wireless80211);
            if (wifi is not null) { NetworkGlyph.Text = ""; NetworkGlyph.Opacity = 1; NetworkButton.ToolTip = $"WLAN: {wifi.Name}"; }
            else if (wired is not null) { NetworkGlyph.Text = ""; NetworkGlyph.Opacity = 1; NetworkButton.ToolTip = $"Ethernet: {wired.Description}"; }
            else { NetworkGlyph.Text = ""; NetworkGlyph.Opacity = 0.4; NetworkButton.ToolTip = "Keine Verbindung"; }
        }
        catch (Exception ex)
        {
            Log.Warn("Netzwerkstatus nicht lesbar", ex);
        }
    }

    // Bis Control Center, Spotlight und Mitteilungen fertig sind (Phase 5/6), öffnen diese
    // Symbole die passenden echten Windows-Bereiche.
    private void Network_Click(object sender, RoutedEventArgs e) => ToggleControlCenter();
    private void Search_Click(object sender, RoutedEventArgs e) => Dispatcher.BeginInvoke(SpotlightWindow.Toggle, System.Windows.Threading.DispatcherPriority.Input);
    private void ControlCenter_Click(object sender, RoutedEventArgs e) => ToggleControlCenter();

    private static ControlCenterWindow? _cc;
    private static DateTime _ccClosedAt;

    /// <summary>Öffnet/schließt das Control Center (ein zweiter Klick auf das Symbol schließt es wie auf dem Mac).</summary>
    private void ToggleControlCenter()
    {
        if (_cc is not null) { _cc.CloseAnimated(); return; }
        if ((DateTime.Now - _ccClosedAt).TotalMilliseconds < 350) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (_cc is not null) return;
            _cc = ControlCenterWindow.ShowOn(Monitor);
            _cc.Closed += (_, _) => { _cc = null; _ccClosedAt = DateTime.Now; };
        }, System.Windows.Threading.DispatcherPriority.Input);
    }
    private void Clock_Click(object sender, RoutedEventArgs e) => Dispatcher.BeginInvoke(() => NotificationCenterWindow.Toggle(Monitor), System.Windows.Threading.DispatcherPriority.Input);
}
