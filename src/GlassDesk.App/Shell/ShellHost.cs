using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using GlassDesk.App.Services;
using GlassDesk.Core;
using GlassDesk.Design.Theming;
using GlassDesk.Interop;
using Microsoft.Win32;

namespace GlassDesk.App.Shell;

/// <summary>
/// Baut die Oberfläche auf allen Monitoren auf, blendet sie bei Vollbild passend aus
/// und räumt beim Beenden vollständig auf.
/// </summary>
public sealed class ShellHost : IDisposable
{
    private static readonly string[] StartSurfaces = ["StartMenuExperienceHost", "SearchHost", "SearchApp"];

    public static ShellHost? Current { get; private set; }

    public WindowTracker Tracker { get; }
    public TaskbarController Taskbar { get; } = new();
    public ExplorerBridge Explorer { get; } = new();
    public bool AnyFullscreen { get; private set; }

    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    private const int VK_CONTROL = 0x11, VK_ESCAPE = 0x1B, VK_LWIN = 0x5B, VK_RWIN = 0x5C;

    private readonly List<DesktopWindow> _desktops = new();
    private readonly List<MenuBarWindow> _menuBars = new();
    private DockWindow? _dock;
    private DynamicIslandWindow? _island;
    private CalendarReminders? _reminders;
    private DateTime _peekUntil;
    private bool _startWasOpen;
    private IReadOnlyList<MonitorInfo> _monitors = [];
    private readonly ShakeCursor _shake = new();
    private readonly DispatcherTimer _rebuildDebounce = new() { Interval = TimeSpan.FromMilliseconds(800) };
    private readonly DispatcherTimer _visibilityTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private int _bottomEdgeTicks;
    private readonly DispatcherTimer _assetsDebounce = new() { Interval = TimeSpan.FromMilliseconds(1500) };
    private FileSystemWatcher? _assetsWatcher;
    private bool _disposed;

    public string ActiveAppName { get; private set; } = "Explore 26";
    public string? ActiveExe { get; private set; }
    public bool ActiveIsDesktop { get; private set; } = true;
    public event Action? ActiveAppChanged;
    /// <summary>Das aktive Fenster – fremdes Programm oder eigenes (Explore 26, Schreibtisch). Ziel der Menübefehle.</summary>
    public nint ActiveWindow { get; private set; }

    public IReadOnlyList<DesktopWindow> Desktops => _desktops;
    public DesktopWindow? PrimaryDesktop => _desktops.FirstOrDefault(d => d.IsPrimaryDesktop);

    public ShellHost()
    {
        Current = this;
        Tracker = new WindowTracker();
        Tracker.ForegroundChanged += OnForegroundChanged;
        // Store-Apps bekommen ihren Titel oft erst nach dem Öffnen – dann den Namen oben links nachziehen
        Tracker.WindowsChanged += RefreshActiveApp;
        Tracker.WindowShown += Taskbar.OnWindowShown;
        Tracker.WindowShown += Explorer.OnWindowShown;
        Tracker.WindowCloakChanged += h => { if (h == Win.GetForegroundWindow()) UpdateVisibility(); };
        Tracker.WindowShown += h => Application.Current.Dispatcher.BeginInvoke(() => KeepBelowMenuBar(h), DispatcherPriority.Background);
        Tracker.WindowMoved += h => { try { KeepBelowMenuBar(h); } catch (Exception ex) { Log.Error("Fenstergrenze", ex); } };
        _rebuildDebounce.Tick += (_, _) => { _rebuildDebounce.Stop(); Rebuild(); };
        _visibilityTimer.Tick += (_, _) => UpdateVisibility();
        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        WallpaperService.Changed += RefreshWallpapers;
        ThemeManager.Changed += OnThemeChanged;
        WatchAssets();
    }

    private void WatchAssets()
    {
        try
        {
            Directory.CreateDirectory(Path.Combine(AppPaths.UserAssetsDir, "icons"));
            Directory.CreateDirectory(Path.Combine(AppPaths.UserAssetsDir, "wallpapers"));
            _assetsWatcher = new FileSystemWatcher(AppPaths.UserAssetsDir) { IncludeSubdirectories = true, EnableRaisingEvents = true };
            void Changed() => Application.Current.Dispatcher.BeginInvoke(() => { _assetsDebounce.Stop(); _assetsDebounce.Start(); });
            _assetsWatcher.Created += (_, _) => Changed();
            _assetsWatcher.Changed += (_, _) => Changed();
            _assetsWatcher.Deleted += (_, _) => Changed();
            _assetsWatcher.Renamed += (_, _) => Changed();
            _assetsDebounce.Tick += (_, _) =>
            {
                _assetsDebounce.Stop();
                IconService.ReloadAssets();
                WallpaperService.Invalidate();
                Rebuild();
            };
        }
        catch (Exception ex) { Log.Warn("Assets-Ordner wird nicht überwacht", ex); }
    }

    public void Start()
    {
        if (App.Settings.Shell.HideTaskbar) Taskbar.Hide();
        Build();
        if (Tracker.LastExternalForeground != 0) OnForegroundChanged(Tracker.LastExternalForeground, false);
        _visibilityTimer.Start();
        MemoryService.Start();
        AirPodsService.CaseOpened += AirPodsWindow.ShowFor; AirPodsService.CloseCard = AirPodsWindow.CloseOpen;
        AirPodsService.Start();
        _shake.Update();
        _reminders = new CalendarReminders();
        Log.Info($"Oberfläche gestartet auf {_desktops.Count} Monitor(en).");
    }

    private void Build()
    {
        _monitors = Monitors.All();
        if (_monitors.Count == 0) { Log.Error("Keine Monitore gefunden."); return; }
        int dockIndex = Math.Clamp(App.Settings.Shell.DockMonitor, 0, _monitors.Count - 1);

        foreach (var m in _monitors)
        {
            if (!App.Settings.Shell.ShowMenuBarOnAllMonitors && !m.IsPrimary) continue;
            var bar = new MenuBarWindow(this, m);
            bar.Show();
            _menuBars.Add(bar);
        }
        _dock = new DockWindow(this, _monitors[dockIndex]);
        _dock.Show();

        for (int i = 0; i < _monitors.Count; i++)
        {
            var m = _monitors[i];
            bool hasBar = App.Settings.Shell.ShowMenuBarOnAllMonitors || m.IsPrimary;
            var desktop = new DesktopWindow(m, m.IsPrimary, hasBar ? MenuBarWindow.BarHeight : 0, i == dockIndex ? _dock.ReservedHeight : 0);
            desktop.TaskbarCreated += OnTaskbarCreated;
            desktop.Place(m.Bounds, Win.HWND_BOTTOM);
            desktop.Show();
            _desktops.Add(desktop);
        }
        // Scheint Wallpaper Engine durch, würden sonst die Windows-Desktopsymbole doppelt zu sehen sein
        _hidWindowsIcons = _desktops.Any(d => d.Transparent) && DesktopIcons.SetVisible(false);
        if (_hidWindowsIcons) Log.Info("Wallpaper Engine als Hintergrund – Windows-Desktopsymbole ausgeblendet.");
        WallpaperEngine.Watch();
        if (App.Settings.Desktop.LockScreenFromWallpaperEngine && WallpaperEngine.Active) _ = LockScreenService.ApplyWallpaperEngineAsync();
        BuildIsland();
        UpdateVisibility();
    }

    private void BuildIsland()
    {
        _island?.Close();
        _island = null;
        if (!App.Settings.Island.Enabled || _monitors.FirstOrDefault(m => m.IsPrimary) is not { } primary) return;
        _island = new DynamicIslandWindow(primary);
        _island.Show();
        _island.RaiseTopmost();
    }

    public void RefreshIsland() { BuildIsland(); UpdateVisibility(); }
    public void ApplyDesktopLayout() { foreach (var d in _desktops) d.ApplyLayout(); }

    private bool _hidWindowsIcons;

    private void Teardown()
    {
        WallpaperEngine.Stop();
        if (_hidWindowsIcons && DesktopIcons.WindowsWantsIcons()) DesktopIcons.SetVisible(true);
        _hidWindowsIcons = false;
        Design.Controls.GlassPopup.DisposeStale(all: true);
        _island?.Close();
        _island = null;
        foreach (var d in _desktops) { d.TaskbarCreated -= OnTaskbarCreated; d.Close(); }
        _desktops.Clear();
        foreach (var b in _menuBars) b.Close();
        _menuBars.Clear();
        _dock?.Close();
        _dock = null;
    }

    public void Rebuild()
    {
        if (_disposed) return;
        Teardown();
        Build();
        _shake.Update();
    }

    /// <summary>Symbole/Widgets ein- oder ausblenden, ohne Fenster neu zu erstellen.</summary>
    public void RefreshDesktops()
    {
        Application.Current.Dispatcher.BeginInvoke(() => { foreach (var d in _desktops) d.ApplyOptions(); }, DispatcherPriority.Background);
    }
    public void RefreshDock() => _dock?.Rebuild(force: true);
    public void RefreshDesktopIcons() { foreach (var d in _desktops) d.ReloadIcons(); }
    public void UpdateFeatures() => _shake.Update();

    // ---------------- Sichtbarkeit: Vollbild, Win-Taste ----------------

    /// <summary>
    /// Startmenü oder Suche wirklich sichtbar? Nach dem Schließen behalten sie manchmal den Fokus, Windows
    /// blendet sie aber aus ("cloaked"). Nur auf den Fokus zu schauen ließ Leisten und Dock dann verschwunden.
    /// </summary>
    private bool IsStartSurface(nint hwnd)
    {
        if (hwnd == 0 || Win.IsCloaked(hwnd)) return false;
        var exe = Tracker.PathFor(Win.GetProcessId(hwnd));
        return exe is not null && StartSurfaces.Contains(Path.GetFileNameWithoutExtension(exe), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Strg+Esc: Dock und Menüleiste kurz einblenden, auch über einem Vollbild-Programm.</summary>
    public void PeekShell()
    {
        _peekUntil = DateTime.Now < _peekUntil ? default : DateTime.Now.AddSeconds(5);
        UpdateVisibility();
        foreach (var b in _menuBars) b.RaiseTopmost();
        _island?.RaiseTopmost();
        _dock?.RaiseTopmost();
    }

    /// <summary>
    /// Windows meldet Strg+Esc nur als "Startmenü geöffnet". Beim Öffnen wird einmal nachgesehen, ob
    /// die Win-Taste beteiligt war. Es gibt keinen Tastatur-Hook und keine laufende Abfrage.
    /// </summary>
    private static bool StartOpenedByCtrlEsc()
    {
        bool win = GetAsyncKeyState(VK_LWIN) != 0 | GetAsyncKeyState(VK_RWIN) != 0;
        bool ctrlEsc = GetAsyncKeyState(VK_CONTROL) != 0 | GetAsyncKeyState(VK_ESCAPE) != 0;
        return ctrlEsc && !win;
    }

    /// <summary>
    /// Menüleiste und Dock bleiben immer sichtbar – außer ein Programm läuft auf DIESEM Monitor im
    /// Vollbild. Die Win-Taste zeigt nur das Startmenü und die echte Windows-Taskleiste.
    /// </summary>
    /// <summary>
    /// Wie auf dem Mac: Kein Programm kann seine Titelleiste hinter der Menüleiste verstecken.
    /// Fenster, die zu weit oben landen, werden direkt unter die Menüleiste geschoben (Größe bleibt).
    /// </summary>
    private void KeepBelowMenuBar(nint hwnd)
    {
        if (_disposed || !App.Settings.Features.KeepWindowsBelowMenuBar || hwnd == 0 || !Win.IsWindow(hwnd) || !Win.IsAppWindow(hwnd)) return;
        if (Win.GetProcessId(hwnd) == (uint)Environment.ProcessId || Win.IsIconic(hwnd) || Win.IsZoomed(hwnd)) return;
        if (!ForeignWindow.Has(hwnd, ForeignWindow.WS_CAPTION) && !ForeignWindow.Has(hwnd, ForeignWindow.WS_THICKFRAME)) return;
        if (!Win.GetWindowRect(hwnd, out var r)) return;
        var handle = Monitors.FromWindow(hwnd);
        var bar = _menuBars.FirstOrDefault(b => b.Monitor.Handle == handle);
        if (bar is null || Win.IsFullscreenOn(hwnd, bar.Monitor.Bounds)) return;
        int limit = bar.Monitor.Bounds.Top + (int)Math.Round(MenuBarWindow.BarHeight * bar.Monitor.DpiScale);
        if (r.Top >= limit - 1) return;
        Win.SetWindowPos(hwnd, 0, r.Left, limit, 0, 0, Win.SWP_NOSIZE | Win.SWP_NOZORDER | Win.SWP_NOACTIVATE);
        Log.Info($"Fenster unter die Menüleiste geschoben: {Win.GetTitle(hwnd)}");
    }

    public void UpdateVisibility()
    {
        if (_disposed) return;
        Taskbar.Enforce();
        var fg = Win.GetForegroundWindow();
        bool own = fg != 0 && Win.GetProcessId(fg) == (uint)Environment.ProcessId;
        bool start = IsStartSurface(fg);
        // Maßgeblich ist, was wirklich vorne ist: verpasste oder überholte Meldungen werden hier nachgeholt
        if (fg != 0 && fg != ActiveWindow) UpdateActiveApp(fg, own);
        Taskbar.ShowTemporarily(start);

        bool any = false;
        var fgMonitor = fg != 0 ? Monitors.FromWindow(fg) : 0;
        bool Full(MonitorInfo m) => !own && !start && fgMonitor == m.Handle && Win.IsFullscreenOn(fg, m.Bounds);

        if (DateTime.Now < _peekUntil && (_dock?.IsMouseOver == true || _menuBars.Any(b => b.IsMouseOver))) _peekUntil = DateTime.Now.AddSeconds(2);
        // Wie auf dem Mac: im Vollbild die Maus ganz nach unten schieben holt das Dock kurz hervor
        if (_dock is not null && Full(_dock.Monitor) && Win.GetCursorPos(out var cursor)
            && cursor.Y >= _dock.Monitor.Bounds.Bottom - 2 && cursor.X >= _dock.Monitor.Bounds.Left && cursor.X < _dock.Monitor.Bounds.Right)
        {
            if (++_bottomEdgeTicks >= 2) _peekUntil = DateTime.Now.AddSeconds(3);
        }
        else _bottomEdgeTicks = 0;
        bool peek = DateTime.Now < _peekUntil;
        foreach (var bar in _menuBars)
        {
            bool full = Full(bar.Monitor);
            any |= full;
            bar.SetShellVisible(peek || (!full && !start));
        }
        if (_dock is not null)
        {
            bool full = Full(_dock.Monitor);
            any |= full;
            _dock.SetShellVisible(peek || (!full && !start));
        }
        if (_island is not null) _island.SetShellVisible(peek || (!Full(_island.Monitor) && !start));

        bool slept = false;
        foreach (var d in _desktops)
        {
            bool covered = MemoryService.Saving && !own && !start && fgMonitor == d.Monitor.Handle && Win.IsZoomed(fg);
            bool sleep = (App.Settings.Features.SleepInFullscreen && Full(d.Monitor)) || covered;
            slept |= sleep;
            d.SetAsleep(sleep);
        }
        if (slept && !AnyFullscreen) MemoryService.Schedule();
        AnyFullscreen = any;
    }

    private void RefreshWallpapers() { foreach (var d in _desktops) d.ApplyWallpaper(); }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        if (WallpaperService.ResolvePath(App.Settings.Desktop) is null) WallpaperService.Invalidate();
    }

    private void OnDisplayChanged(object? sender, EventArgs e) =>
        Application.Current.Dispatcher.BeginInvoke(() => { _rebuildDebounce.Stop(); _rebuildDebounce.Start(); });

    private void OnTaskbarCreated()
    {
        Log.Info("Explorer neu gestartet – Oberfläche wird neu angemeldet.");
        if (App.Settings.Shell.HideTaskbar) Application.Current.Dispatcher.BeginInvoke(Taskbar.Hide, DispatcherPriority.Background);
        _rebuildDebounce.Stop();
        _rebuildDebounce.Start();
    }

    private void OnForegroundChanged(nint hwnd, bool own)
    {
        bool startOpen = !own && IsStartSurface(hwnd);
        if (startOpen && !_startWasOpen && App.Settings.Shell.CtrlEscShowsShell && StartOpenedByCtrlEsc())
        {
            Win.SendKeys(0x1B); // Startmenü wieder schließen
            PeekShell();
        }
        _startWasOpen = startOpen;
        UpdateVisibility();
        try
        {
            if (!own) KeepBelowMenuBar(hwnd);
        }
        catch (Exception ex) { Log.Error("Fenstergrenze", ex); }
        foreach (var b in _menuBars) b.RaiseTopmost();
        _island?.RaiseTopmost();
        _dock?.RaiseTopmost();

        UpdateActiveApp(hwnd, own);
    }

    private void RefreshActiveApp()
    {
        if (!_disposed && ActiveWindow != 0 && !ActiveIsDesktop && Win.IsWindow(ActiveWindow)) UpdateActiveApp(ActiveWindow, own: false);
    }

    private void UpdateActiveApp(nint hwnd, bool own)
    {
        if (own)
        {
            if (_desktops.Any(d => d.Handle == hwnd)) SetActive(hwnd, "Explore 26", null, desktop: true);
            else if (Application.Current.Windows.OfType<Window>().FirstOrDefault(w => new System.Windows.Interop.WindowInteropHelper(w).Handle == hwnd) is Design.Controls.GlassWindow gw and not WindowPreview)
                SetActive(hwnd, gw is Finder.FinderWindow ? "Explore 26" : gw.Title, null, desktop: true);
            return;
        }
        switch (Tracker.KindOf(hwnd))
        {
            case ForegroundKind.Transient: return; // Startmenü & Co.: das Programm darunter bleibt das aktive
            case ForegroundKind.Desktop: SetActive(hwnd, "Explore 26", null, desktop: true); return;
        }
        var exe = Tracker.PathFor(Win.GetProcessId(hwnd));
        string name = exe is null || exe.EndsWith("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase) ? Win.GetTitle(hwnd) : AppCatalog.DisplayName(exe);
        if (string.IsNullOrWhiteSpace(name)) return; // noch kein Titel – kommt über RefreshActiveApp nach
        SetActive(hwnd, name, exe, desktop: false);
    }

    private void SetActive(nint hwnd, string name, string? exe, bool desktop)
    {
        ActiveWindow = hwnd;
        if (name == ActiveAppName && exe == ActiveExe && desktop == ActiveIsDesktop) return;
        ActiveAppName = name;
        ActiveExe = exe;
        ActiveIsDesktop = desktop;
        ActiveAppChanged?.Invoke();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _assetsWatcher?.Dispose();
        _assetsDebounce.Stop();
        MemoryService.Stop();
        AudioShare.Stop();
        AirPodsService.CaseOpened -= AirPodsWindow.ShowFor; AirPodsService.CloseCard = null;
        AirPodsService.Stop();
        _visibilityTimer.Stop();
        _rebuildDebounce.Stop();
        _shake.Dispose();
        _reminders?.Dispose();
        SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
        WallpaperService.Changed -= RefreshWallpapers;
        ThemeManager.Changed -= OnThemeChanged;
        try { Teardown(); } catch (Exception ex) { Log.Error("Fehler beim Schließen der Oberfläche", ex); }
        Tracker.Dispose();
        Taskbar.Restore();
        Current = null;
    }
}
