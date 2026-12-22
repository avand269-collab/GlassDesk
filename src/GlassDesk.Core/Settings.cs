using System.Text.Json;
using System.Text.Json.Serialization;

namespace GlassDesk.Core;

public enum ThemeMode { Light, Dark, System }

/// <summary>Wie Glasflächen gerendert werden.</summary>
public enum GlassMaterial
{
    /// <summary>Deckend, ohne Transparenz.</summary>
    Solid,
    /// <summary>Klare Unschärfe hinter dem Fenster (am nächsten an macOS "Liquid Glass").</summary>
    Blur,
    /// <summary>Unschärfe mit Acryl-Körnung.</summary>
    Acrylic,
    /// <summary>Veraltet – wird wie Acryl behandelt (Windows-Acryl funktioniert nicht mit runden Ecken).</summary>
    SystemAcrylic,
}

public sealed class AppSettings
{
    public int SchemaVersion { get; set; } = 5;
    public AppearanceSettings Appearance { get; set; } = new();
    public DesktopSettings Desktop { get; set; } = new();
    public DockSettings Dock { get; set; } = new();
    public ShellSettings Shell { get; set; } = new();
    public WidgetSettings Widgets { get; set; } = new();
    public FeatureSettings Features { get; set; } = new();
    public FinderSettings Finder { get; set; } = new();
    public IslandSettings Island { get; set; } = new();
    public StartupSettings Startup { get; set; } = new();
    /// <summary>"PC" oder "Laptop" – leer heißt: aus dem Setup übernehmen bzw. am Akku erkennen.</summary>
    public string DeviceType { get; set; } = "";
}

/// <summary>Start mit Windows. Alles ist aus, bis der Nutzer es in den Einstellungen einschaltet.</summary>
public sealed class StartupSettings
{
    /// <summary>Mit Windows starten. null = alte Einstellungsdatei, wird aus dem Windows-Autostart übernommen.</summary>
    public bool? StartWithWindows { get; set; }
    /// <summary>Kein Start der Oberfläche im abgesicherten Modus von Windows oder nach fehlgeschlagenen Starts.</summary>
    public bool SafeStart { get; set; } = true;
    /// <summary>Wartezeit nach dem Anmelden, bevor GlassDesk etwas verändert (0 = sofort).</summary>
    public int DelaySeconds { get; set; }
    /// <summary>Wallpaper Engine vor GlassDesk starten, damit der Hintergrund gleich da ist.</summary>
    public bool StartWallpaperEngine { get; set; }
}

/// <summary>Dynamic Island oben in der Bildschirmmitte.</summary>
public sealed class IslandSettings
{
    public bool Enabled { get; set; } = true;
    /// <summary>"Notch" hängt am oberen Rand, "Island" schwebt als Kapsel.</summary>
    public string Style { get; set; } = "Notch";
    public double Width { get; set; } = 190;
    public double Height { get; set; } = 28;
    public bool Glass { get; set; }
    public bool ExpandOnHover { get; set; } = true;
    public bool ShowMedia { get; set; } = true;
    public bool ShowVolume { get; set; } = true;
    public bool ShowCalendar { get; set; } = true;
    public bool ShowNotifications { get; set; } = true;
    public bool ShowClockWhenIdle { get; set; }
}

/// <summary>Eine App, die nur auf dem GlassDesk-Schreibtisch liegt (es wird keine Datei angelegt).</summary>
public sealed class DesktopAppEntry
{
    public string Target { get; set; } = "";
    public string Name { get; set; } = "";
}

public sealed class WidgetPlacement
{
    public string Kind { get; set; } = "";
    public double X { get; set; }
    public double Y { get; set; }
}

/// <summary>Einzelne Funktionen, die man abschalten kann (spart Arbeitsspeicher).</summary>
public sealed class FeatureSettings
{
    public bool DesktopSearchBar { get; set; } = true;
    public bool WindowPreviews { get; set; } = true;
    public bool ShakeToFindCursor { get; set; } = true;
    public bool FinderReplacesExplorer { get; set; } = true;
    public bool NowPlayingWidget { get; set; } = true;
    public bool ClockSeconds { get; set; }
    /// <summary>Im Vollbild Widgets und Desktop-Symbole aus dem Speicher nehmen.</summary>
    public bool SleepInFullscreen { get; set; } = true;
    /// <summary>Nicht benötigte Daten nach kurzer Zeit freigeben.</summary>
    public bool ReleaseIdleMemory { get; set; } = true;
    /// <summary>Speicher-Modus: Auto (nach RAM-Größe), Leistung, Ausgewogen oder Sparsam.</summary>
    public string MemoryMode { get; set; } = "Auto";
    /// <summary>Mac-Fensterknöpfe links an anderen Programmen (nur bei normaler Windows-Titelleiste).</summary>
    public bool MacButtonsOnApps { get; set; } = true;
    /// <summary>Karte mit Akkustand zeigen, wenn ein AirPods-Case in der Nähe geöffnet wird.</summary>
    public bool AirPodsPopup { get; set; } = true;
    /// <summary>Gekoppelte AirPods beim Öffnen des Case gleich verbinden – wie am iPhone.</summary>
    public bool AirPodsAutoConnect { get; set; } = true;
    /// <summary>Zweites Ausgabegerät für „Ton teilen“ (Windows-Geräte-ID).</summary>
    public string? AudioShareDevice { get; set; }
    /// <summary>Verzögerung des zweiten Geräts in Millisekunden, damit beide gleichzeitig klingen.</summary>
    public int AudioShareDelayMs { get; set; } = 150;
    /// <summary>Programme nicht hinter die Menüleiste rutschen lassen.</summary>
    public bool KeepWindowsBelowMenuBar { get; set; } = true;
}

public sealed class FinderSettings
{
    public List<string> RecentFolders { get; set; } = new();
    /// <summary>Zuletzt gewählte Ansicht in Explore 26 (Icons, List, Columns, Gallery).</summary>
    public string ViewMode { get; set; } = "Icons";
    /// <summary>Selbst eingestellte Spaltenbreiten der Listenansicht.</summary>
    public Dictionary<string, double> ColumnWidths { get; set; } = new();
    /// <summary>Zuletzt offene Fenster samt Tabs – werden beim Zurückkehren wiederhergestellt.</summary>
    public List<FinderSession> Session { get; set; } = new();
}

public sealed class FinderSession
{
    public List<string> Tabs { get; set; } = new();
    public int Active { get; set; }
    public string ViewMode { get; set; } = "Icons";
    public double Left { get; set; }
    public double Top { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
}

public sealed class WidgetSettings
{
    /// <summary>Ort für das Wetter (leer = Wetter-Widget aus, es wird nichts abgefragt).</summary>
    public string? WeatherCity { get; set; }
    public double? WeatherLatitude { get; set; }
    public double? WeatherLongitude { get; set; }
}

public sealed class DesktopSettings
{
    /// <summary>Leer = erstes Bild aus Assets\wallpapers, sonst das eingebaute Motiv.</summary>
    public string? WallpaperPath { get; set; }
    /// <summary>"GlassDesk" = eigenes Bild, "WallpaperEngine" = bewegter Hintergrund von Wallpaper Engine scheint durch.</summary>
    public string WallpaperSource { get; set; } = "GlassDesk";
    /// <summary>Bild von Wallpaper Engine (Hauptmonitor) auch als Sperrbildschirm von Windows verwenden.</summary>
    public bool LockScreenFromWallpaperEngine { get; set; }
    public bool ShowIcons { get; set; } = true;
    public bool ShowWidgets { get; set; } = true;
    public double IconSize { get; set; } = 48;
    /// <summary>Zusätzlicher Abstand zwischen den Symbolen.</summary>
    public double GridSpacing { get; set; } = 10;
    public double TextSize { get; set; } = 12;
    /// <summary>"Bottom" = Name unter dem Symbol, "Right" = daneben.</summary>
    public string LabelPosition { get; set; } = "Bottom";
    /// <summary>Vom Schreibtisch entfernte Objekte. Die Dateien selbst bleiben unverändert.</summary>
    public List<string> HiddenItems { get; set; } = new();
    public List<DesktopAppEntry> AddedApps { get; set; } = new();
    /// <summary>null = Standardanordnung.</summary>
    public List<WidgetPlacement>? Widgets { get; set; }
    /// <summary>Symbole, die auf einen anderen Monitor gezogen wurden: Pfad → Monitorname.</summary>
    public Dictionary<string, string> IconMonitors { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public enum DockEdge { Bottom, Left, Right }

public sealed class DockSettings
{
    public DockEdge Edge { get; set; } = DockEdge.Bottom;
    public double IconSize { get; set; } = 54;
    public bool Magnification { get; set; } = true;
    public double MagnifiedSize { get; set; } = 76;
    public bool ShowRunningIndicators { get; set; } = true;
    /// <summary>Glasleiste über die ganze Bildschirmbreite statt nur um die Symbole.</summary>
    public bool LongBar { get; set; }
    /// <summary>Angeheftete Einträge: Pfad zu .exe/.lnk, eine URI (ms-settings:) oder glassdesk:finder / glassdesk:settings.</summary>
    public List<string>? Pinned { get; set; }
    /// <summary>In Windows angeheftete Apps, die im Dock ausgeblendet wurden (Windows selbst bleibt unverändert).</summary>
    public List<string> HiddenWindowsPins { get; set; } = new();
    /// <summary>Eigene Reihenfolge der Dock-Symbole (per Ziehen festgelegt).</summary>
    public List<string> Order { get; set; } = new();
    /// <summary>App-Symbole: "Original" (wie die App), "Angepasst" (Rand weg, eckige Kacheln abgerundet), "Kacheln" (alles auf macOS-Kacheln).</summary>
    public string IconStyle { get; set; } = "Angepasst";
}

public sealed class ShellSettings
{
    /// <summary>Windows-Taskleiste ausblenden, solange GlassDesk läuft.</summary>
    public bool HideTaskbar { get; set; } = true;
    public bool ShowMenuBarOnAllMonitors { get; set; } = true;
    public int DockMonitor { get; set; } = 0; // 0 = Hauptmonitor
    /// <summary>Tastenkombination für Spotlight: "Alt+Space" oder "Ctrl+Space".</summary>
    public string SpotlightHotkey { get; set; } = "Alt+Space";
    /// <summary>Win+Alt+Leertaste zeigt Dock und Menüleiste (Win+Leertaste selbst gehört Windows).</summary>
    public bool WinAltSpaceShowsShell { get; set; } = true;
    /// <summary>Strg+Esc zeigt Dock und Menüleiste (auch im Vollbild) statt des Startmenüs.</summary>
    public bool CtrlEscShowsShell { get; set; } = true;
}

public sealed class AppearanceSettings
{
    public ThemeMode Theme { get; set; } = ThemeMode.Dark;
    public string Accent { get; set; } = "Blue";
    public GlassMaterial Material { get; set; } = GlassMaterial.Blur;
    /// <summary>Multiplikator für die Deckkraft der Glas-Tönung (1 = Standard).</summary>
    public double TintFactor { get; set; } = 1.0;
    public bool Animations { get; set; } = true;
    public bool ReduceTransparency { get; set; }
    /// <summary>Schwarzer Mauszeiger im Mac-Stil (Originalschema wird gesichert).</summary>
    public bool MacCursor { get; set; } = true;
    public bool LiquidGlass { get; set; } = true;
    /// <summary>Stärke von Lichtbrechung und Glanz (0,3 bis 1,5).</summary>
    public double LiquidStrength { get; set; } = 1.0;
    /// <summary>Sprache der Oberfläche: Auto (wie Windows), de oder en.</summary>
    public string Language { get; set; } = "Auto";
}

public static class SettingsStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>Tägliche Sicherungen der Einstellungen (eine Datei pro Tag, wird am selben Tag überschrieben).</summary>
    public static string AutoBackupDir => Path.Combine(AppPaths.BackupDir, "einstellungen");

    /// <summary>Für Tests und Werkzeuge: dann wird nie in die echte Einstellungsdatei geschrieben.</summary>
    public static bool ReadOnly { get; set; }

    public static AppSettings Load()
    {
        var path = AppPaths.SettingsFile;
        // Ist die Kopie im Programmordner neuer (z. B. nach Neuinstallation oder auf einem frischen Konto), gilt sie
        if (File.Exists(AppPaths.KeptSettingsFile) && TryRead(AppPaths.KeptSettingsFile) is { } kept
            && (!File.Exists(path) || File.GetLastWriteTimeUtc(AppPaths.KeptSettingsFile) > File.GetLastWriteTimeUtc(path).AddSeconds(2)))
        {
            Log.Info($"Einstellungen aus dem Programmordner übernommen ({AppPaths.KeptSettingsName}).");
            return Migrate(kept);
        }
        if (!File.Exists(path))
        {
            // Datei fehlt (z. B. versehentlich gelöscht): letzte Sicherung nehmen statt alles zurückzusetzen
            if (LatestBackup() is { } backup && TryRead(backup) is { } restored)
            {
                Log.Warn($"Einstellungsdatei fehlte – Sicherung geladen: {Path.GetFileName(backup)}");
                return Migrate(restored);
            }
            return new AppSettings();
        }
        try
        {
            var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Options) ?? new AppSettings();
            return Migrate(loaded);
        }
        catch (Exception ex)
        {
            Log.Error("Einstellungen beschädigt – letzte Sicherung wird verwendet.", ex);
            try { MoveToBackup(path, "settings-beschaedigt.json"); } catch (Exception e2) { Log.Error("Backup fehlgeschlagen", e2); }
            if (LatestBackup() is { } backup && TryRead(backup) is { } restored) return Migrate(restored);
            return new AppSettings();
        }
    }

    private static AppSettings? TryRead(string file)
    {
        try { return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(file), Options); }
        catch (Exception) { return null; }
    }

    /// <summary>Alle Sicherungen, neueste zuerst.</summary>
    public static IReadOnlyList<string> Backups()
    {
        try { return Directory.Exists(AutoBackupDir) ? Directory.GetFiles(AutoBackupDir, "settings-*.json").OrderByDescending(f => f, StringComparer.Ordinal).ToList() : []; }
        catch (Exception) { return []; }
    }

    private static string? LatestBackup() => Backups().FirstOrDefault();

    /// <summary>Beim Start: heutige Sicherung anlegen bzw. auffrischen. Es wird nie eine Sicherung gelöscht.</summary>
    public static void BackupNow()
    {
        if (ReadOnly) return;
        try
        {
            if (!File.Exists(AppPaths.SettingsFile) || TryRead(AppPaths.SettingsFile) is null) return;
            Directory.CreateDirectory(AutoBackupDir);
            File.Copy(AppPaths.SettingsFile, Path.Combine(AutoBackupDir, $"settings-{DateTime.Now:yyyy-MM-dd}.json"), overwrite: true);
        }
        catch (Exception ex) { Log.Warn("Sicherung der Einstellungen fehlgeschlagen", ex); }
    }

    /// <summary>Eine Sicherung zurückholen (die aktuelle Datei wird vorher selbst gesichert).</summary>
    public static AppSettings? Restore(string backup)
    {
        if (TryRead(backup) is not { } restored) return null;
        try { if (File.Exists(AppPaths.SettingsFile)) File.Copy(AppPaths.SettingsFile, Path.Combine(AutoBackupDir, $"settings-{DateTime.Now:yyyy-MM-dd-HHmmss}-vor-wiederherstellung.json"), overwrite: true); }
        catch (Exception ex) { Log.Warn("Aktuelle Einstellungen vor dem Zurückholen nicht gesichert", ex); }
        return Migrate(restored);
    }

    private static AppSettings Migrate(AppSettings loaded)
    {
        {
            if (loaded.SchemaVersion < 2)
            {
                loaded.Dock.Pinned = null; // Dock wird jetzt aus den Windows-Pins aufgebaut
                loaded.SchemaVersion = 2;
            }
            if (loaded.SchemaVersion < 3)
            {
                loaded.Dock.LongBar = false; // Das Dock passt sich wieder den angehefteten Apps an
                loaded.SchemaVersion = 3;
            }
            if (loaded.SchemaVersion < 4)
            {
                if (loaded.Desktop.IconSize >= 64) loaded.Desktop.IconSize = 48; // Symbole waren zu groß
                loaded.SchemaVersion = 4;
            }
            if (loaded.SchemaVersion < 5)
            {
                if (loaded.Startup.DelaySeconds == 8) loaded.Startup.DelaySeconds = 0; // sofort starten statt 8 s warten
                loaded.SchemaVersion = 5;
            }
            return loaded;
        }
    }

    public static void Save(AppSettings settings)
    {
        if (ReadOnly) return;
        try
        {
            Directory.CreateDirectory(AppPaths.RoamingDir);
            var path = AppPaths.SettingsFile;
            var tmp = path + ".tmp";
            // Direkt auf die Festplatte schreiben: übersteht auch einen Neustart kurz danach
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                var bytes = System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(settings, Options));
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush(flushToDisk: true);
            }
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception ex)
        {
            Log.Error("Einstellungen konnten nicht gespeichert werden.", ex);
        }
        SaveKeptCopy(settings);
    }

    /// <summary>Gleiche Einstellungen auch in den Programmordner schreiben (nur wenn GlassDesk installiert ist).</summary>
    private static void SaveKeptCopy(AppSettings settings)
    {
        try
        {
            if (!Directory.Exists(AppPaths.InstallDir)) return;
            var tmp = AppPaths.KeptSettingsFile + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(settings, Options));
            File.Move(tmp, AppPaths.KeptSettingsFile, overwrite: true);
        }
        catch (Exception ex) { Log.Warn("Einstellungen im Programmordner nicht gespeichert", ex); }
    }

    /// <summary>Verschiebt eine Datei in einen Zeitstempel-Ordner unter backups (nie löschen).</summary>
    public static string? MoveToBackup(string file, string? newName = null)
    {
        if (!File.Exists(file)) return null;
        var dir = Path.Combine(AppPaths.BackupDir, DateTime.Now.ToString("yyyyMMdd-HHmmss"));
        Directory.CreateDirectory(dir);
        var dest = Path.Combine(dir, newName ?? Path.GetFileName(file));
        File.Move(file, dest);
        return dest;
    }

    internal static JsonSerializerOptions JsonOptions => Options;
}
