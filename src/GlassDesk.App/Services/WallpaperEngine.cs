using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using GlassDesk.Core;
using Microsoft.Win32;

namespace GlassDesk.App.Services;

/// <summary>
/// Zusammenarbeit mit Wallpaper Engine: GlassDesk liest nur dessen Einstellungsdatei (config.json),
/// um das Vorschaubild des gewählten Hintergrunds für die Glaseffekte zu nehmen. Es wird nichts in
/// Wallpaper Engine verändert und nichts eingeschleust – der bewegte Hintergrund scheint einfach durch.
/// </summary>
public static class WallpaperEngine
{
    private static FileSystemWatcher? _watcher;
    private static readonly System.Windows.Threading.DispatcherTimer Debounce = new() { Interval = TimeSpan.FromMilliseconds(600) };

    /// <summary>In den Einstellungen gewählt und Wallpaper Engine läuft gerade.</summary>
    public static bool Active => App.Settings.Desktop.WallpaperSource == "WallpaperEngine" && IsRunning;

    private static bool _running;
    private static DateTime _runningChecked = DateTime.MinValue;
    private static string? _preview;
    private static bool _previewRead;

    /// <summary>Läuft Wallpaper Engine? (höchstens alle 5 Sekunden neu nachgesehen)</summary>
    public static bool IsRunning
    {
        get
        {
            if ((DateTime.UtcNow - _runningChecked).TotalSeconds < 5) return _running;
            _runningChecked = DateTime.UtcNow;
            return _running = CheckRunning();
        }
    }

    /// <summary>Vorschaubild des aktuellen Hintergrunds (zwischengespeichert, bis er in Wallpaper Engine gewechselt wird).</summary>
    public static string? CurrentPreview
    {
        get
        {
            if (!_previewRead) { _preview = PreviewImage(); _previewRead = true; }
            return _preview;
        }
    }

    private static bool CheckRunning()
    {
        {
            foreach (var name in new[] { "wallpaper64", "wallpaper32" })
            {
                var procs = Process.GetProcessesByName(name);
                bool any = procs.Length > 0;
                foreach (var p in procs) p.Dispose();
                if (any) return true;
            }
            return false;
        }
    }

    /// <summary>
    /// Wallpaper Engine starten, falls es noch nicht läuft, und kurz warten, bis es da ist –
    /// damit der Schreibtisch gleich mit dem bewegten Hintergrund aufgebaut wird.
    /// </summary>
    public static void EnsureRunning(int timeoutSeconds = 15)
    {
        _runningChecked = DateTime.MinValue;
        if (IsRunning || InstallDir() is not { } dir) return;
        var exe = Path.Combine(dir, Environment.Is64BitOperatingSystem ? "wallpaper64.exe" : "wallpaper32.exe");
        if (!File.Exists(exe)) return;
        try
        {
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = dir })?.Dispose();
            Log.Info("Wallpaper Engine wird mitgestartet.");
        }
        catch (Exception ex) { Log.Warn("Wallpaper Engine konnte nicht gestartet werden", ex); return; }
        var end = DateTime.UtcNow.AddSeconds(timeoutSeconds);
        while (DateTime.UtcNow < end)
        {
            Thread.Sleep(300);
            if (CheckRunning()) { Thread.Sleep(1500); break; } // kurz Zeit lassen, bis das Bild gezeichnet wird
        }
        _runningChecked = DateTime.MinValue;
    }

    /// <summary>Installationsordner (über die Steam-Bibliotheken gesucht).</summary>
    public static string? InstallDir()
    {
        foreach (var lib in SteamLibraries())
        {
            var dir = Path.Combine(lib, "steamapps", "common", "wallpaper_engine");
            if (File.Exists(Path.Combine(dir, "config.json"))) return dir;
        }
        return null;
    }

    public static bool IsInstalled => InstallDir() is not null;

    private static IEnumerable<string> SteamLibraries()
    {
        string? steam = null;
        try { steam = (Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam")?.GetValue("SteamPath") as string)?.Replace('/', '\\'); } catch (Exception) { }
        steam ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam");
        yield return steam;
        var vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        if (!File.Exists(vdf)) yield break;
        string text;
        try { text = File.ReadAllText(vdf); } catch (Exception) { yield break; }
        foreach (Match m in Regex.Matches(text, "\"path\"\\s+\"([^\"]+)\""))
            yield return m.Groups[1].Value.Replace(@"\\", @"\");
    }

    /// <summary>Vorschaubild des Hintergrunds auf einem Monitor (0 = erster). Fällt auf Monitor 0 zurück.</summary>
    public static string? PreviewImage(int monitor = 0)
    {
        try
        {
            if (InstallDir() is not { } dir) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "config.json")));
            foreach (var user in doc.RootElement.EnumerateObject())
            {
                if (user.Value.ValueKind != JsonValueKind.Object
                    || !user.Value.TryGetProperty("general", out var general)
                    || !general.TryGetProperty("wallpaperconfig", out var cfg)
                    || !cfg.TryGetProperty("selectedwallpapers", out var selected)) continue;
                foreach (var key in new[] { $"Monitor{monitor}", "Monitor0" })
                {
                    if (!selected.TryGetProperty(key, out var entry) || !entry.TryGetProperty("file", out var file)) continue;
                    var folder = Path.GetDirectoryName(file.GetString()?.Replace('/', '\\'));
                    if (folder is null) continue;
                    var preview = PreviewIn(folder);
                    if (preview is not null) return preview;
                }
            }
        }
        catch (Exception ex) { Log.Warn("Wallpaper Engine: Einstellungen nicht lesbar", ex); }
        return null;
    }

    private static string? PreviewIn(string folder)
    {
        try
        {
            var project = Path.Combine(folder, "project.json");
            if (File.Exists(project))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(project));
                if (doc.RootElement.TryGetProperty("preview", out var p) && p.GetString() is { Length: > 0 } name && File.Exists(Path.Combine(folder, name)))
                    return Path.Combine(folder, name);
            }
        }
        catch (Exception) { }
        foreach (var name in new[] { "preview.jpg", "preview.png", "preview.gif" })
            if (File.Exists(Path.Combine(folder, name))) return Path.Combine(folder, name);
        return null;
    }

    /// <summary>Wechselt man in Wallpaper Engine den Hintergrund, passen sich die Glaseffekte an.</summary>
    public static void Watch()
    {
        Stop();
        if (App.Settings.Desktop.WallpaperSource != "WallpaperEngine" || InstallDir() is not { } dir) return;
        try
        {
            _watcher = new FileSystemWatcher(dir, "config.json") { NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size, EnableRaisingEvents = true };
            _watcher.Changed += (_, _) => System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => { Debounce.Stop(); Debounce.Start(); });
            Debounce.Tick -= OnDebounce;
            Debounce.Tick += OnDebounce;
        }
        catch (Exception ex) { Log.Warn("Wallpaper Engine wird nicht beobachtet", ex); }
    }

    private static void OnDebounce(object? sender, EventArgs e)
    {
        Debounce.Stop();
        _previewRead = false;
        WallpaperService.Invalidate();
        // Neuer Hintergrund in Wallpaper Engine → Sperrbildschirm gleich mitziehen
        if (App.Settings.Desktop.LockScreenFromWallpaperEngine) _ = LockScreenService.ApplyWallpaperEngineAsync();
    }

    public static void Stop()
    {
        _watcher?.Dispose();
        _watcher = null;
        Debounce.Stop();
    }
}
