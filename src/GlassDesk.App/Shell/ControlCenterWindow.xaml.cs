using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using GlassDesk.App.Services;
using GlassDesk.Core;
using GlassDesk.Design.Controls;
using GlassDesk.Design.Theming;
using GlassDesk.Interop;
using Windows.Devices.Radios;

namespace GlassDesk.App.Shell;

/// <summary>
/// Control Center: echte Systemwerte (WLAN, Bluetooth, Netzwerk, Medien, Helligkeit,
/// Lautstärke, Energieprofil). Was Windows ablehnt, wird angezeigt – nichts wird vorgetäuscht.
/// </summary>
public partial class ControlCenterWindow : Window
{
    private readonly MonitorInfo _monitor;
    private readonly MediaService _media = new();
    private readonly DispatcherTimer _brightnessDebounce = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private Radio? _wifi, _bt;
    private bool _loading = true;
    private bool _closing;
    private readonly DateTime _openedAt = DateTime.Now;

    public ControlCenterWindow(MonitorInfo monitor)
    {
        _monitor = monitor;
        InitializeComponent();
        Loaded += OnLoaded;
        // Kurz nach dem Öffnen Fokuswechsel ignorieren (der Klick auf die Menüleiste ist noch nicht ganz fertig).
        Deactivated += (_, _) => { if ((DateTime.Now - _openedAt).TotalMilliseconds > 500) CloseAnimated(); else Dispatcher.BeginInvoke(() => Activate(), DispatcherPriority.Input); };
        KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) CloseAnimated(); };
        _brightnessDebounce.Tick += (_, _) => { _brightnessDebounce.Stop(); ApplyBrightness(); };
        _media.Changed += info => Dispatcher.BeginInvoke(() => ShowMedia(info));
        // Schließen, sobald irgendein anderes Fenster in den Vordergrund kommt (auch Desktop/Dock-Klicks)
        Action<nint, bool> onForeground = (hwnd, _) =>
        {
            if ((DateTime.Now - _openedAt).TotalMilliseconds < 500) return;
            if (hwnd != new System.Windows.Interop.WindowInteropHelper(this).Handle) Dispatcher.BeginInvoke(CloseAnimated);
        };
        if (ShellHost.Current is { } host) host.Tracker.ForegroundChanged += onForeground;
        Closed += (_, _) =>
        {
            if (ShellHost.Current is { } h) h.Tracker.ForegroundChanged -= onForeground;
            ClosePanes();
            _media.Dispose();
        };
    }

    /// <summary>Öffnet das Control Center rechts unter der Menüleiste des Monitors.</summary>
    public static ControlCenterWindow ShowOn(MonitorInfo monitor)
    {
        var w = new ControlCenterWindow(monitor);
        double s = monitor.DpiScale;
        w.Left = monitor.Bounds.Right / s - w.Width - 8;
        w.Top = monitor.Bounds.Top / s + MenuBarWindow.BarHeight + 6;
        w.Show();
        w.Activate();
        return w;
    }

    /// <summary>Rechtsklick auf eine Kachel: "Zu Einstellungen wechseln" wie in Windows.</summary>
    private void AddSettingsMenus()
    {
        void Attach(FrameworkElement tileChild, string uri)
        {
            for (DependencyObject? d = tileChild; d is not null; d = VisualTreeHelper.GetParent(d))
            {
                if (d is not Border { Tag: "tile" } tile) continue;
                var item = new MenuItem { Header = "Zu Einstellungen wechseln" };
                item.Click += (_, _) => { CloseAnimated(); ShellActions.Launch(uri); };
                tile.ContextMenu = new ContextMenu { Items = { item } };
                return;
            }
        }
        Attach(WifiToggle, "ms-settings:network-wifi");
        Attach(BtToggle, "ms-settings:bluetooth");
        Attach(NetToggle, "ms-settings:network-status");
        Attach(PowerSub, "ms-settings:powersleep");
        Attach(BrightnessSlider, "ms-settings:display");
        Attach(VolumeSlider, "ms-settings:sound");
        Attach(DarkToggle, "ms-settings:colors");
        Attach(GlassToggle, "ms-settings:easeofaccess-visualeffects");
        Attach(MediaTitle, "ms-settings:apps-volume");
    }

    private readonly List<BlurPane> _panes = new();
    private CompositionBackdrop? _backdrop;

    /// <summary>Hinter die Kacheln echte, rund zugeschnittene Glasflächen legen.</summary>
    private void CreateBlurPanes()
    {
        var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        var origin = PointToScreen(new Point(0, 0));
        var end = PointToScreen(new Point(ActualWidth, ActualHeight));
        var dpi = VisualTreeHelper.GetDpi(this);
        var tiles = FindTiles(Root).Where(b => b.IsVisible && b.ActualWidth > 0).ToList();
        try
        {
            // Bevorzugt: Kompositions-API mit weich gerundeten Ecken
            _backdrop = new CompositionBackdrop(new Native.RECT { Left = (int)origin.X, Top = (int)origin.Y, Right = (int)Math.Ceiling(end.X), Bottom = (int)Math.Ceiling(end.Y) });
            _backdrop.SetShapes(tiles.Select(b =>
            {
                var tl = b.PointToScreen(new Point(0, 0));
                return ((float)(tl.X - origin.X), (float)(tl.Y - origin.Y), (float)(b.ActualWidth * dpi.DpiScaleX), (float)(b.ActualHeight * dpi.DpiScaleY), (float)(b.CornerRadius.TopLeft * dpi.DpiScaleX));
            }).ToList());
            _backdrop.Show(hwnd);
        }
        catch (Exception ex)
        {
            // Rückfall: einzelne DWM-Flächen (Ecken nicht ganz so weich)
            Log.Warn("Kompositions-Glas nicht verfügbar – Rückfall auf DWM-Flächen", ex);
            _backdrop?.Dispose();
            _backdrop = null;
            foreach (var b in tiles)
            {
                var tl = b.PointToScreen(new Point(0, 0));
                var br = b.PointToScreen(new Point(b.ActualWidth, b.ActualHeight));
                var pane = new BlurPane(new Native.RECT { Left = (int)Math.Round(tl.X), Top = (int)Math.Round(tl.Y), Right = (int)Math.Round(br.X), Bottom = (int)Math.Round(br.Y) },
                    (int)Math.Round(b.CornerRadius.TopLeft * dpi.DpiScaleX));
                pane.Show();
                _panes.Add(pane);
            }
        }
        // Control Center wieder über die Glasflächen legen
        Win.SetWindowPos(hwnd, Win.HWND_TOPMOST, 0, 0, 0, 0, Win.SWP_NOMOVE | Win.SWP_NOSIZE);
        Activate();
    }

    private void ClosePanes()
    {
        foreach (var p in _panes) p.Close();
        _panes.Clear();
        _backdrop?.Dispose();
        _backdrop = null;
    }

    private static IEnumerable<Border> FindTiles(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is Border { Tag: "tile" } b) { yield return b; continue; }
            foreach (var t in FindTiles(child)) yield return t;
        }
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        CreateBlurPanes();
        AddSettingsMenus();
        Animate(open: true);

        DarkToggle.IsChecked = ThemeManager.IsDark;
        GlassToggle.IsChecked = !App.Settings.Appearance.ReduceTransparency;
        UpdateNetwork();
        LoadVolume();
        LoadPower();
        LoadBrightness();
        _ = _media.StartAsync();

        var (wifi, bt, error) = await RadioService.GetAsync();
        _wifi = wifi; _bt = bt;
        UpdateRadios(error);
        _loading = false;
    }

    // ---------------- Animation (wie macOS: kurz einblenden und leicht herunterschweben) ----------------

    private void Animate(bool open, Action? done = null)
    {
        var duration = Motion.Enabled ? TimeSpan.FromMilliseconds(open ? 240 : 140) : TimeSpan.Zero;
        var ease = new CubicEase { EasingMode = open ? EasingMode.EaseOut : EasingMode.EaseIn };
        var fade = new DoubleAnimation(open ? 1 : 0, duration) { EasingFunction = ease };
        if (done is not null) fade.Completed += (_, _) => done();
        Root.BeginAnimation(OpacityProperty, fade);

    }

    public void CloseAnimated()
    {
        if (_closing) return;
        _closing = true;
        ClosePanes();
        Animate(open: false, () => Close());
    }

    // ---------------- WLAN / Bluetooth / Netzwerk ----------------

    private void UpdateRadios(string? error)
    {
        if (_wifi is null) { WifiToggle.IsEnabled = false; WifiSub.Text = error ?? "Kein WLAN-Adapter"; }
        else
        {
            WifiToggle.IsChecked = _wifi.State == RadioState.On;
            var (ssid, isWlan, connected) = NetworkService.Current();
            WifiSub.Text = Loc.T(_wifi.State != RadioState.On ? "Aus" : isWlan && connected ? ssid : "Nicht verbunden");
        }
        if (_bt is null) { BtToggle.IsEnabled = false; BtSub.Text = error ?? "Kein Bluetooth"; }
        else
        {
            BtToggle.IsChecked = _bt.State == RadioState.On;
            BtSub.Text = Loc.T(_bt.State == RadioState.On ? "Ein" : "Aus");
        }
    }

    private void UpdateNetwork()
    {
        var (name, isWlan, connected) = NetworkService.Current();
        NetToggle.IsChecked = connected;
        NetSub.Text = Loc.T(!connected ? "Keine Internetverbindung" : isWlan ? $"WLAN · {name}" : "Ethernet · Verbunden");
    }

    private async void Wifi_Click(object sender, RoutedEventArgs e)
    {
        if (_wifi is null || _loading) return;
        bool want = WifiToggle.IsChecked == true;
        WifiSub.Text = Loc.T(want ? "Wird eingeschaltet …" : "Wird ausgeschaltet …");
        bool ok = await RadioService.SetAsync(_wifi, want);
        UpdateRadios(ok ? null : "Windows hat die Änderung abgelehnt");
        if (!ok) WifiSub.Text = "Änderung abgelehnt";
    }

    private async void Bluetooth_Click(object sender, RoutedEventArgs e)
    {
        if (_bt is null || _loading) return;
        bool want = BtToggle.IsChecked == true;
        BtSub.Text = Loc.T(want ? "Wird eingeschaltet …" : "Wird ausgeschaltet …");
        bool ok = await RadioService.SetAsync(_bt, want);
        UpdateRadios(null);
        if (!ok) BtSub.Text = "Änderung abgelehnt";
    }

    private void WifiSettings_Click(object sender, RoutedEventArgs e) { CloseAnimated(); ShellActions.Launch("ms-settings:network-wifi"); }
    private void BluetoothSettings_Click(object sender, RoutedEventArgs e) { CloseAnimated(); ShellActions.Launch("ms-settings:bluetooth"); }
    private void NetworkSettings_Click(object sender, RoutedEventArgs e) { CloseAnimated(); ShellActions.Launch("ms-settings:network-status"); }

    // ---------------- Medien ----------------

    private void ShowMedia(MediaInfo? info)
    {
        if (info is null || string.IsNullOrWhiteSpace(info.Title))
        {
            MediaTitle.Text = Loc.T("Nichts wird abgespielt");
            MediaArtist.Text = string.Empty;
            Artwork.Source = null;
            PlayGlyph.Text = Loc.T("");
            return;
        }
        MediaTitle.Text = info.Title;
        MediaArtist.Text = string.IsNullOrWhiteSpace(info.Artist) ? info.App : info.Artist;
        Artwork.Source = info.Artwork;
        PlayGlyph.Text = Loc.T(info.IsPlaying ? "" : "");
    }

    private async void PlayPause_Click(object sender, RoutedEventArgs e) => await _media.PlayPauseAsync();
    private async void Next_Click(object sender, RoutedEventArgs e) => await _media.NextAsync();
    private async void Prev_Click(object sender, RoutedEventArgs e) => await _media.PreviousAsync();

    // ---------------- Kacheln ----------------

    private void Cast_Click(object sender, RoutedEventArgs e) { ((ToggleButton)sender).IsChecked = false; CloseAnimated(); Win.SendKeys(ShellActions.VK_LWIN, 0x4B); }
    private void Lock_Click(object sender, RoutedEventArgs e) { ((ToggleButton)sender).IsChecked = false; CloseAnimated(); ShellActions.Lock(); }

    private void Screenshot_Click(object sender, RoutedEventArgs e)
    {
        ((ToggleButton)sender).IsChecked = false;
        CloseAnimated();
        Dispatcher.BeginInvoke(() => ShellActions.Launch("ms-screenclip:"), DispatcherPriority.Background);
    }

    private void Dark_Click(object sender, RoutedEventArgs e)
    {
        var mode = DarkToggle.IsChecked == true ? Core.ThemeMode.Dark : Core.ThemeMode.Light;
        App.Settings.Appearance.Theme = mode;
        App.SaveSettings();
        ThemeManager.SetMode(mode);
    }

    private void Glass_Click(object sender, RoutedEventArgs e)
    {
        bool glass = GlassToggle.IsChecked == true;
        App.Settings.Appearance.ReduceTransparency = !glass;
        App.SaveSettings();
        ThemeManager.SetMaterial(glass ? App.Settings.Appearance.Material : GlassMaterial.Solid);
    }

    private void More_Click(object sender, RoutedEventArgs e) { CloseAnimated(); Win.SendKeys(ShellActions.VK_LWIN, 0x41); }

    // ---------------- Energie ----------------

    private List<PowerPlan> _plans = new();

    private async void LoadPower()
    {
        var status = System.Windows.Forms.SystemInformation.PowerStatus;
        string source = status.BatteryChargeStatus.HasFlag(System.Windows.Forms.BatteryChargeStatus.NoSystemBattery)
            ? "Netzbetrieb"
            : $"Akku {status.BatteryLifePercent:P0}" + (status.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online ? " · lädt" : "");
        PowerSub.Text = source;
        _plans = await Task.Run(PowerPlans.List);
        var active = _plans.FirstOrDefault(p => p.IsActive);
        if (active is not null) PowerSub.Text = $"{source} · {active.Name}";
    }

    private void Power_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = (UIElement)sender, Placement = PlacementMode.Bottom };
        foreach (var plan in _plans)
        {
            var mi = new MenuItem { Header = plan.Name, IsCheckable = true, IsChecked = plan.IsActive };
            var id = plan.Id;
            mi.Click += (_, _) =>
            {
                if (!PowerPlans.Activate(id)) Windows.MacAlert.Show(null, "Energie", "Windows hat das Energieprofil nicht gewechselt.", Windows.AlertKind.Warning);
                LoadPower();
            };
            menu.Items.Add(mi);
        }
        if (_plans.Count > 0) menu.Items.Add(new Separator());
        var settings = new MenuItem { Header = "Energieeinstellungen …" };
        settings.Click += (_, _) => { CloseAnimated(); ShellActions.Launch("ms-settings:powersleep"); };
        menu.Items.Add(settings);
        menu.IsOpen = true;
    }

    // ---------------- Helligkeit (DDC/CI) ----------------

    private async void LoadBrightness()
    {
        var value = await Task.Run(() => Brightness.Get(_monitor.Handle));
        if (value is double v)
        {
            BrightnessSlider.Value = v;
            BrightnessSlider.IsEnabled = true;
            BrightnessSub.Text = string.Empty;
            BrightnessSub.Visibility = Visibility.Collapsed;
        }
        else
        {
            BrightnessSlider.IsEnabled = false;
            BrightnessSub.Text = Loc.T("Dieser Monitor erlaubt keine Helligkeitssteuerung (DDC/CI im Monitormenü aktivieren).");
        }
    }

    private void Brightness_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!BrightnessSlider.IsEnabled || !IsLoaded) return;
        _brightnessDebounce.Stop();
        _brightnessDebounce.Start();
    }

    private async void ApplyBrightness()
    {
        double v = BrightnessSlider.Value;
        bool ok = await Task.Run(() => Brightness.Set(_monitor.Handle, v));
        if (!ok)
        {
            BrightnessSub.Visibility = Visibility.Visible;
            BrightnessSub.Text = Loc.T("Der Monitor hat die Helligkeit nicht übernommen.");
        }
    }

    // ---------------- Lautstärke ----------------

    private bool _volumeLoading;

    private void LoadVolume()
    {
        _volumeLoading = true;
        var v = Audio.Get();
        if (v is null)
        {
            VolumeSlider.IsEnabled = false;
            VolumeSub.Text = Loc.T("Kein Ausgabegerät gefunden");
        }
        else
        {
            VolumeSlider.Value = v.Value.level;
            VolumeGlyph.Text = Loc.T(v.Value.muted ? "" : "");
            VolumeSub.Text = v.Value.device;
        }
        _volumeLoading = false;
    }

    private void Volume_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_volumeLoading || !IsLoaded) return;
        if (!Audio.SetLevel((float)e.NewValue)) VolumeSub.Text = "Lautstärke konnte nicht gesetzt werden";
    }

    private void Mute_Click(object sender, RoutedEventArgs e)
    {
        var v = Audio.Get();
        if (v is null) return;
        Audio.SetMute(!v.Value.muted);
        LoadVolume();
    }
}
