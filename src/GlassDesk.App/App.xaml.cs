using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using GlassDesk.App.Shell;
using GlassDesk.App.Windows;
using GlassDesk.Core;
using GlassDesk.Design.Theming;

namespace GlassDesk.App;

public partial class App : Application
{
    private Mutex? _singleInstance;
    private EventWaitHandle? _shutdownEvent;
    private RegisteredWaitHandle? _shutdownWait;
    private HotkeyManager? _hotkeys;
    private TrayIcon? _tray;
    private GalleryWindow? _gallery;
    private ShellHost? _shell;
    /// <summary>Nur die erste, wirklich laufende Instanz darf Windows zurücksetzen.</summary>
    private static bool _ownsSession;

    public static AppSettings Settings { get; private set; } = new();

    /// <summary>Laptop: Akku-Anzeige und Batterie-Einstellungen werden eingeblendet, am PC nicht.</summary>
    public static bool IsLaptop
    {
        get
        {
            if (Settings.DeviceType is "PC" or "Laptop") return Settings.DeviceType == "Laptop";
            string? fromSetup = null;
            try { fromSetup = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\GlassDesk")?.GetValue("DeviceType") as string; } catch (Exception) { }
            Settings.DeviceType = fromSetup is "PC" or "Laptop" ? fromSetup : GlassDesk.App.Services.PowerInfo.HasBattery ? "Laptop" : "PC";
            return Settings.DeviceType == "Laptop";
        }
    }

    static App()
    {
        // Muss vor der ersten Animation passieren: flüssig auf 240-Hz-Monitoren.
        Motion.ConfigureFrameRate(240);
    }

    /// <summary>Für Selbsttests: Oberfläche und Windows-Zustand bleiben unberührt.</summary>
    public static bool TestMode { get; set; }

    /// <summary>Version für die Anzeige, z. B. „0.7.1 Beta“.</summary>
    public static string DisplayVersion =>
        (typeof(App).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false).FirstOrDefault() as System.Reflection.AssemblyInformationalVersionAttribute)?.InformationalVersion
            .Replace("-beta", " Beta") ?? "";

    /// <summary>GlassDesk normal beenden (Windows wird zurückgestellt) und gleich wieder starten.</summary>
    /// <summary>Windows-Autostart an die Einstellung anpassen (z. B. nach einer Neuinstallation wieder eintragen).</summary>
    private static void SyncAutostart()
    {
        try
        {
            var current = GlassDesk.Interop.WindowsSettings.ReadRunValue(AppPaths.AutostartValueName);
            // Alte Einstellungsdatei: so übernehmen, wie es in Windows eingestellt ist
            if (Settings.Startup.StartWithWindows is null) { Settings.Startup.StartWithWindows = current is not null; SaveSettings(); }
            SetAutostart(Settings.Startup.StartWithWindows == true);
        }
        catch (Exception ex) { Log.Warn("Autostart konnte nicht abgeglichen werden", ex); }
    }

    /// <summary>Eintrag unter „Ausführen“ des Benutzers setzen oder entfernen (kein Dienst, keine Boot-Einstellung).</summary>
    public static void SetAutostart(bool on)
    {
        var exe = Path.Combine(AppPaths.InstallDir, "GlassDesk.exe");
        if (!File.Exists(exe)) exe = Environment.ProcessPath ?? exe;
        var wanted = $"\"{exe}\" --autostart";
        var current = GlassDesk.Interop.WindowsSettings.ReadRunValue(AppPaths.AutostartValueName);
        if (on && current != wanted) { GlassDesk.Interop.WindowsSettings.WriteRunValue(AppPaths.AutostartValueName, wanted); Log.Info("Autostart eingetragen."); }
        else if (!on && current is not null) { GlassDesk.Interop.WindowsSettings.RemoveRunValue(AppPaths.AutostartValueName); Log.Info("Autostart entfernt."); }
    }

    /// <summary>Eine Sicherung der Einstellungen übernehmen und GlassDesk neu starten.</summary>
    public static bool RestoreSettings(string backup)
    {
        if (SettingsStore.Restore(backup) is not { } restored) return false;
        Settings = restored;
        SaveSettings();
        Log.Info($"Einstellungen aus Sicherung geladen: {System.IO.Path.GetFileName(backup)}");
        Restart();
        return true;
    }

    public static void Restart()
    {
        try
        {
            if (Environment.ProcessPath is { } exe) Process.Start(new ProcessStartInfo(exe, "--restart") { UseShellExecute = false });
        }
        catch (Exception ex) { Log.Error("Neustart", ex); return; }
        Current.Shutdown();
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        if (TestMode) return;
        AppPaths.ProcessTag = "app";
        _singleInstance = new Mutex(true, AppPaths.SingleInstanceMutexName, out bool isFirst);
        if (!isFirst && e.Args.Contains("--restart"))
        {
            // Neustart: warten, bis die alte Instanz Windows zurückgestellt und sich beendet hat
            try { isFirst = _singleInstance.WaitOne(TimeSpan.FromSeconds(20)); }
            catch (AbandonedMutexException) { isFirst = true; }
        }
        if (!isFirst)
        {
            Log.Info("GlassDesk läuft bereits – zweite Instanz beendet.");
            _singleInstance.Dispose();
            _singleInstance = null;
            Shutdown();
            return;
        }

        DispatcherUnhandledException += (_, args) =>
        {
            Log.Error("Unbehandelter Fehler (UI)", args.Exception);
            args.Handled = true; // weiterlaufen statt abstürzen
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            Log.Error("Unbehandelter Fehler", args.ExceptionObject as Exception);
            EmergencyRestore();
        };

        // Ohne angenommene Nutzungsbedingungen startet nichts – noch bevor Windows angefasst wird
        var early = SettingsStore.Load();
        GlassDesk.App.Services.Loc.Initialize(early.Appearance.Language);
        if (!GlassDesk.App.Services.Terms.EnsureAccepted(GlassDesk.App.Services.Loc.English))
        {
            _singleInstance.Dispose();
            _singleInstance = null;
            Shutdown();
            return;
        }

        // Start mit Windows: erst prüfen und kurz warten, bevor irgendetwas verändert wird
        bool fromAutostart = e.Args.Contains("--autostart", StringComparer.OrdinalIgnoreCase);
        string? guardReason = null;
        if (fromAutostart)
        {
            if (early.Startup.StartWithWindows == false)
            {
                Log.Info("Autostart-Eintrag gefunden, Start mit Windows ist aber ausgeschaltet – beendet.");
                _singleInstance.Dispose();
                _singleInstance = null;
                Shutdown();
                return;
            }
            if (early.Startup.SafeStart)
            {
                guardReason = GlassDesk.App.Services.StartupGuard.Check();
                if (guardReason is null && GlassDesk.App.Services.StartupGuard.Wait(early.Startup.DelaySeconds)) guardReason = "Shift wurde beim Start gedrückt.";
            }
        }
        if (guardReason is null && early.Startup.StartWallpaperEngine && early.Desktop.WallpaperSource == "WallpaperEngine")
            GlassDesk.App.Services.WallpaperEngine.EnsureRunning();

        _ownsSession = true;
        base.OnStartup(e);
        GlassDesk.Interop.ShellNative.OnError = (text, ex) => Log.Warn(text, ex);
        Log.Info("GlassDesk startet.");

        try
        {
            WindowsStateService.BeginSession();
            StartWatcher();
            // Für echtes Glas nötig; wird beim Beenden auf den vorherigen Wert zurückgesetzt
            if (GlassDesk.Interop.WindowsSettings.ReadPersonalize("EnableTransparency") != 1)
            {
                GlassDesk.Interop.WindowsSettings.WritePersonalize("EnableTransparency", 1);
                GlassDesk.Interop.WindowsSettings.BroadcastThemeChange();
            }
        }
        catch (Exception ex) { Log.Error("Windows-Zustand konnte nicht gesichert werden.", ex); }

        SettingsStore.BackupNow(); // tägliche Sicherung – geht dabei etwas verloren, ist der Stand von heute noch da
        Settings = SettingsStore.Load();
        if (!File.Exists(AppPaths.KeptSettingsFile)) SaveSettings(); // Einstellungsdatei im Programmordner sofort anlegen
        GlassDesk.App.Services.Loc.Initialize(Settings.Appearance.Language); GlassDesk.App.Services.SliderDrag.Register(); GlassDesk.App.Services.IconArt.Style = Settings.Dock.IconStyle;
        if (GlassDesk.App.Services.Loc.English)
        {
            System.Globalization.CultureInfo.DefaultThreadCurrentCulture = GlassDesk.App.Services.Loc.Culture;
            System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = GlassDesk.App.Services.Loc.Culture;
            Thread.CurrentThread.CurrentCulture = GlassDesk.App.Services.Loc.Culture;
            Thread.CurrentThread.CurrentUICulture = GlassDesk.App.Services.Loc.Culture;
        }
        Motion.Enabled = Settings.Appearance.Animations;
        ThemeManager.Initialize(Settings.Appearance);
        // Menüs, Tooltips und Popups bekommen echte, rund zugeschnittene Glasflächen
        GlassDesk.Design.Controls.GlassPopup.BackdropFactory = (x, y, w, h, r, owner) =>
        {
            var b = new CompositionBackdrop(new GlassDesk.Interop.Native.RECT { Left = x, Top = y, Right = x + w, Bottom = y + h });
            b.SetShapes([(0f, 0f, (float)w, (float)h, (float)r)]);
            b.Show(owner);
            return b;
        };
        if (Settings.Appearance.MacCursor && !Services.CursorTheme.IsActive())
        {
            var (ok, msg) = Services.CursorTheme.Apply();
            if (!ok) Log.Warn("Mac-Mauszeiger: " + msg);
        }

        // Wiederherstellungs-App kann GlassDesk sauber beenden lassen.
        _shutdownEvent = new EventWaitHandle(false, EventResetMode.AutoReset, AppPaths.ShutdownEventName);
        _shutdownWait = ThreadPool.RegisterWaitForSingleObject(_shutdownEvent,
            (_, _) => Dispatcher.BeginInvoke(() => { Log.Info("Beenden angefordert (Wiederherstellung)."); Shutdown(); }),
            null, Timeout.Infinite, true);

        _hotkeys = new HotkeyManager();
        if (!_hotkeys.Register(ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Shift, Key.Q, EmergencyExit))
            Log.Warn("Not-Aus-Tastenkombination Strg+Alt+Shift+Q ist bereits belegt.");

        RegisterSpotlightHotkey();
        RegisterShellHotkey();
        _tray = new TrayIcon(OpenSettings, OpenRecovery, () => Shutdown());
        SessionEnding += (_, _) => PrepareForSystemExit();

        // Abgesicherter Start: Shift beim Start gedrückt halten oder --safe → nur Tray-Symbol, keine Oberfläche.
        bool safe = guardReason is not null || e.Args.Contains("--safe", StringComparer.OrdinalIgnoreCase) || Keyboard.IsKeyDown(Key.LeftShift) || Keyboard.IsKeyDown(Key.RightShift);
        SyncAutostart();
        if (safe)
        {
            Log.Warn("Abgesicherter Start – Oberfläche wird nicht geladen." + (guardReason is null ? "" : " Grund: " + guardReason));
            _tray.ShowBalloon("GlassDesk – abgesicherter Start", (guardReason is null ? "" : guardReason + " ") + "Die Oberfläche wurde nicht geladen. Über das Tray-Symbol kannst du GlassDesk normal starten oder die Wiederherstellung öffnen.");
        }
        else
        {
            // Zähler für den sicheren Start: wird gelöscht, sobald GlassDesk eine Minute stabil läuft
            GlassDesk.App.Services.StartupGuard.MarkStarting();
            var stable = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
            stable.Tick += (_, _) => { stable.Stop(); GlassDesk.App.Services.StartupGuard.MarkOk(); };
            stable.Start();
            try
            {
                _shell = new ShellHost();
                _shell.Start();
            }
            catch (Exception ex)
            {
                Log.Error("Oberfläche konnte nicht gestartet werden", ex);
                _shell?.Dispose();
                _shell = null;
                EmergencyRestore();
                MessageBox.Show($"Die GlassDesk-Oberfläche konnte nicht gestartet werden. Windows wurde wiederhergestellt.\n\n{ex.Message}", "GlassDesk", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        if (e.Args.Contains("--gallery", StringComparer.OrdinalIgnoreCase)) OpenGallery();

        // Nach dem Aufbau nicht mehr benötigten Startspeicher an Windows zurückgeben
        var trim = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
        trim.Tick += (_, _) => { trim.Stop(); TrimMemory(); };
        trim.Start();
    }

    private SettingsWindow? _settings;

    public void OpenSettings() => OpenSettings(null);

    /// <summary>Öffnet die Systemeinstellungen (optional direkt auf einer Seite).</summary>
    public void OpenSettings(string? page)
    {
        if (_settings is { IsLoaded: true })
        {
            if (_settings.WindowState == WindowState.Minimized) _settings.WindowState = WindowState.Normal;
            _settings.Activate();
            if (page is not null) _settings.ShowPage(page);
            return;
        }
        _settings = new SettingsWindow(page);
        _settings.Closed += (_, _) => _settings = null;
        _settings.Show();
    }

    public string SpotlightHotkeyInUse { get; private set; } = "–";

    /// <summary>Alt+Leertaste (oder die gewählte Kombination) öffnet Spotlight. Ist sie belegt, wird Strg+Leertaste versucht.</summary>
    public void RegisterSpotlightHotkey()
    {
        if (_hotkeys is null) return;
        _hotkeys.Unregister("spotlight");
        var wanted = Settings.Shell.SpotlightHotkey;
        foreach (var combo in new[] { wanted, wanted == "Alt+Space" ? "Ctrl+Space" : "Alt+Space" })
        {
            var mods = combo.StartsWith("Ctrl") ? ModifierKeys.Control : ModifierKeys.Alt;
            if (_hotkeys.Register(mods, Key.Space, () => GlassDesk.App.Shell.SpotlightWindow.Toggle(), "spotlight"))
            {
                SpotlightHotkeyInUse = combo == "Alt+Space" ? "Alt+Leertaste" : "Strg+Leertaste";
                Log.Info($"Spotlight-Tastenkombination: {SpotlightHotkeyInUse}");
                return;
            }
            Log.Warn($"Spotlight-Tastenkombination {combo} ist bereits belegt.");
        }
        SpotlightHotkeyInUse = "– (belegt)";
    }

    public bool ShellHotkeyActive { get; private set; }

    /// <summary>Win+Alt+Leertaste: Dock und Menüleiste einblenden (auch im Vollbild), nochmal drücken blendet sie aus.</summary>
    public void RegisterShellHotkey()
    {
        if (_hotkeys is null) return;
        _hotkeys.Unregister("shell");
        ShellHotkeyActive = false;
        if (!Settings.Shell.WinAltSpaceShowsShell) return;
        ShellHotkeyActive = _hotkeys.Register(ModifierKeys.Windows | ModifierKeys.Alt, Key.Space, () => _shell?.PeekShell(), "shell");
        if (ShellHotkeyActive) Log.Info("Dock-Tastenkombination: Win+Alt+Leertaste");
        else Log.Warn("Win+Alt+Leertaste ist bereits belegt.");
    }

    /// <summary>Vor Neustart/Abmelden: Taskleiste zurückholen, damit Windows sauber weiterläuft.</summary>
    public void PrepareForSystemExit()
    {
        SaveSettings();
        EmergencyRestore();
    }

    public void OpenGallery()
    {
        if (_gallery is { IsLoaded: true })
        {
            if (_gallery.WindowState == WindowState.Minimized) _gallery.WindowState = WindowState.Normal;
            _gallery.Activate();
            return;
        }
        _gallery = new GalleryWindow();
        _gallery.Closed += (_, _) => _gallery = null;
        _gallery.Show();
    }

    public void OpenRecovery()
    {
        var exe = AppPaths.RecoveryExePath;
        if (!File.Exists(exe))
        {
            GlassDesk.App.Windows.MacAlert.Show(null, "Wiederherstellung nicht gefunden", $"Die Wiederherstellungs-App fehlt:\n{exe}", GlassDesk.App.Windows.AlertKind.Warning);
            return;
        }
        Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
    }

    public static void TrimMemory()
    {
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, blocking: false, compacting: true);
        GlassDesk.Interop.ShellNative.TrimMemory();
    }

    /// <summary>Für Selbsttests: Einstellungen des Benutzers nicht überschreiben.</summary>
    public static bool DisableSaving { get; set; }

    public static void SaveSettings()
    {
        if (DisableSaving) return;
        SettingsStore.Save(Settings);
        Log.Info($"Einstellungen gespeichert (Dynamic Island {(Settings.Island.Enabled ? "an" : "aus")}).");
    }

    /// <summary>Strg+Alt+Shift+Q: Taskleiste sofort zurückholen und GlassDesk beenden.</summary>
    private void EmergencyExit()
    {
        Log.Warn("Not-Aus ausgelöst.");
        EmergencyRestore();
        Shutdown();
    }

    /// <summary>
    /// Kleiner eigener Prozess, der nur auf das Ende von GlassDesk wartet. Bei einem Absturz kann GlassDesk
    /// nichts mehr selbst zurückstellen – Mauszeiger und Desktopsymbole blieben sonst verändert.
    /// </summary>
    private static void StartWatcher()
    {
        try
        {
            var exe = AppPaths.RecoveryExePath;
            if (!File.Exists(exe)) { Log.Warn("Wiederherstellungs-App fehlt – nach einem Absturz stellt sich Windows nicht von selbst zurück."); return; }
            Process.Start(new ProcessStartInfo(exe, ["--watch", Environment.ProcessId.ToString()]) { UseShellExecute = false, CreateNoWindow = true })?.Dispose();
        }
        catch (Exception ex) { Log.Warn("Absturzschutz nicht gestartet", ex); }
    }

    private static bool _restored;

    private static void EmergencyRestore()
    {
        if (_restored || !_ownsSession) return;
        _restored = true;
        try { WindowsStateService.EndSession(); }
        catch (Exception ex) { Log.Error("Wiederherstellung fehlgeschlagen", ex); }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (!_ownsSession) { base.OnExit(e); return; } // zweiter Start oder Selbsttest: laufende Sitzung nicht anfassen
        Log.Info("GlassDesk wird beendet.");
        if (_shell is not null) GlassDesk.App.Services.StartupGuard.MarkOk(); // sauber beendet = Start war in Ordnung
        SaveSettings();
        try { _shell?.Dispose(); } catch (Exception ex) { Log.Error("Fehler beim Beenden der Oberfläche", ex); }
        EmergencyRestore(); // Windows ist danach wieder genau wie vor GlassDesk
        _tray?.Dispose();
        _hotkeys?.Dispose();
        _shutdownWait?.Unregister(null);
        _shutdownEvent?.Dispose();
        if (_singleInstance is not null)
        {
            try { _singleInstance.ReleaseMutex(); } catch (ApplicationException) { }
            _singleInstance.Dispose();
        }
        base.OnExit(e);
    }
}
