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
    public int SchemaVersion { get; set; } = 4;
    public AppearanceSettings Appearance { get; set; } = new();
    public DesktopSettings Desktop { get; set; } = new();
    public DockSettings Dock { get; set; } = new();
    public ShellSettings Shell { get; set; } = new();
    public WidgetSettings Widgets { get; set; } = new();
    public FeatureSettings Features { get; set; } = new();
    public FinderSettings Finder { get; set; } = new();
    public IslandSettings Island { get; set; } = new();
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

    public static AppSettings Load()
    {
        var path = AppPaths.SettingsFile;
        if (!File.Exists(path)) return new AppSettings();
        try
        {
            var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Options) ?? new AppSettings();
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
            return loaded;
        }
        catch (Exception ex)
        {
            Log.Error("Einstellungen beschädigt – Standardwerte werden verwendet.", ex);
            try { MoveToBackup(path, "settings-beschaedigt.json"); } catch (Exception e2) { Log.Error("Backup fehlgeschlagen", e2); }
            return new AppSettings();
        }
    }

    public static void Save(AppSettings settings)
    {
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
