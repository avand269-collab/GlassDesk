using System.Collections.Concurrent;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GlassDesk.Core;
using GlassDesk.Interop;

namespace GlassDesk.App.Services;

/// <summary>
/// Liefert alle Symbole. Reihenfolge: Dateien aus "Apple icons" bzw. dem Assets-Ordner,
/// sonst das echte Programmsymbol – ohne Rahmen. Ordner und Dateitypen werden nur einmal
/// gezeichnet und wiederverwendet (spart Arbeitsspeicher und macht große Ordner schnell).
/// </summary>
public static class IconService
{
    private static readonly StaWorker Worker = new("GlassDesk.Icons");
    /// <summary>Eigene Threads für Dateien (Fotos, Verknüpfungen …), damit große Ordner Dock und Menüs nicht ausbremsen.</summary>
    private static readonly StaPool Files = new("GlassDesk.FileIcons", Math.Clamp(Environment.ProcessorCount / 2, 2, 4));
    private static readonly ConcurrentDictionary<string, Task<ImageSource?>> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, Task<ImageSource?>> FileCache = new(StringComparer.OrdinalIgnoreCase);
    private static Dictionary<string, string> _assets = new();
    private static readonly string[] ImageExtensions = [".png", ".ico", ".jpg", ".jpeg", ".webp", ".bmp", ".tif", ".tiff", ".gif"];
    private static readonly string[] PhotoExtensions = [".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".heic", ".tif", ".tiff"];
    private static readonly string[] ThumbExtensions = [".mp4", ".mov", ".mkv", ".avi", ".wmv", ".pdf", ".psd", ".svg"];

    /// <summary>Welche Namen zu welchem Programm gehören ("imagesN" = Dateien im Ordner "Apple icons\Icons").</summary>
    private static readonly Dictionary<string, string[]> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["glassdesk:finder"] = ["explore26", "images9"],
        ["glassdesk:start"] = ["finder", "images4"],
        ["explorer"] = ["explore26", "images9"],
        ["glassdesk:settings"] = ["glassdesk"],
        ["glassdesk:trash"] = ["trash", "trashempty", "papierkorb", "papierkorbleer", "recyclebin"],
        ["glassdesk:trashfull"] = ["trashfull", "papierkorbvoll", "recyclebinfull"],
        ["glassdesk:trashdark"] = ["trashdark"],
        ["glassdesk:trashfulldark"] = ["trashfulldark"],
        // Windows-Programme mit passendem Mac-Gegenstück (Dateien in "Apple icons\Icons\macOS 26")
        ["microsoft.windows.photos"] = ["photos", "images7"],
        ["microsoft.windowsmaps"] = ["maps"],
        ["maps"] = ["maps"],
        ["microsoft.bingweather"] = ["weather"],
        ["wetter"] = ["weather"],
        ["microsoft.todos"] = ["reminders"],
        ["microsoft.people"] = ["contacts"],
        ["kontakte"] = ["contacts"],
        ["microsoft.zunevideo"] = ["tv"],
        ["microsoft.windowssoundrecorder"] = ["voicememos"],
        ["soundrecorder"] = ["voicememos"],
        ["snippingtool"] = ["screenshot"],
        ["microsoft.screensketch"] = ["screenshot"],
        ["ms-screenclip:"] = ["screenshot"],
        ["msinfo32"] = ["systeminformation"],
        ["eventvwr"] = ["console"],
        ["diskmgmt"] = ["diskutility"],
        ["cmd"] = ["terminal"],
        ["powershell"] = ["terminal"],
        ["pwsh"] = ["terminal"],
        ["copilot"] = ["siri"],
        ["microsoft.copilot"] = ["siri"],
        ["mspaint"] = ["freeform"],
        ["paint"] = ["freeform"],
        ["vlc"] = ["quicktimeplayer"],
        ["wmplayer"] = ["quicktimeplayer"],
        ["control"] = ["settings", "systemsettings", "images8"],
        ["keepass"] = ["passwords"],
        ["bitwarden"] = ["passwords"],
        ["1password"] = ["passwords"],
        ["microsoftteams"] = ["facetime", "images15"],
        ["ms-teams"] = ["facetime", "images15"],
        ["glassdesk:logo"] = ["menulogo", "menubarlogo", "icons8macos100", "icons8macos50", "applelogo"],
        ["ms-settings:"] = ["settings", "systemsettings", "systemeinstellungen", "images8"],
        ["systemsettings"] = ["settings", "images8"],
        ["einstellungen"] = ["settings", "images8"],
        ["settings"] = ["settings", "images8"],
        ["calc"] = ["calculator", "rechner", "apple1", "images2"],
        ["calculatorapp"] = ["calculator", "rechner", "apple1", "images2"],
        ["rechner"] = ["calculator", "apple1", "images2"],
        ["notepad"] = ["notepad", "notes", "notizen", "apple", "images6"],
        ["editor"] = ["notes", "apple", "images6"],
        ["glassdesk:calendar"] = ["kalender", "calendar"],
        ["microsoft.windowsalarms"] = ["clock", "images3"],
        ["alarms"] = ["clock", "images3"],
        ["microsoft.windowscalculator"] = ["calculator", "apple1", "images2"],
        ["microsoft.windowsnotepad"] = ["notes", "apple", "images6"],
        ["microsoft.zunemusic"] = ["music", "images5"],
        ["microsoft.windowscamera"] = ["facetime", "images15"],
        ["microsoft.windowsstore"] = ["appstore", "images"],
        ["whatsapp.root"] = ["whatsapp"],
        ["5319275a.whatsappdesktop"] = ["whatsapp"],
        ["whatsapp"] = ["whatsapp"],
        ["microsoft.microsoftstickynotes"] = ["notes", "notizen", "apple", "images6"],
        ["stickynotes"] = ["notes", "notizen", "apple", "images6"],
        ["kurznotizen"] = ["notes", "notizen", "apple", "images6"],
        ["uhr"] = ["clock", "images3"],
        ["time"] = ["clock", "images3"],
        ["photos"] = ["photos", "fotos", "images7"],
        ["fotos"] = ["photos", "images7"],
        ["microsoft.photos"] = ["photos", "images7"],
        ["medienwiedergabe"] = ["music", "images5"],
        ["microsoft.media.player"] = ["music", "images5"],
        ["kamera"] = ["facetime", "images15"],
        ["windowscamera"] = ["facetime", "images15"],
        ["microsoft store"] = ["appstore", "images"],
        ["winstore.app"] = ["appstore", "images"],
        ["outlook"] = ["outlook", "images10", "mail"],
        ["olk"] = ["outlook", "images10", "mail"],
        ["onenote"] = ["onenote", "images11"],
        ["onenotem"] = ["onenote", "images11"],
        ["excel"] = ["excel", "images12"],
        ["powerpnt"] = ["powerpoint", "images13"],
        ["powerpoint"] = ["powerpoint", "images13"],
        ["winword"] = ["word", "images14"],
        ["word"] = ["word", "images14"],
        ["chrome"] = ["chrome", "googlechrome"],
        ["msedge"] = ["edge", "microsoftedge", "safari"],
        ["wt"] = ["terminal", "windowsterminal"],
        ["windowsterminal"] = ["terminal"],
        ["code"] = ["vscode", "visualstudiocode"],
        ["taskmgr"] = ["activitymonitor", "taskmanager"],
    };

    /// <summary>Dateitypen, die das passende App-Symbol auf der Dokumentseite tragen.</summary>
    private static readonly Dictionary<string, string> DocumentApps = new(StringComparer.OrdinalIgnoreCase)
    {
        [".doc"] = "word", [".docx"] = "word", [".rtf"] = "word",
        [".xls"] = "excel", [".xlsx"] = "excel", [".csv"] = "excel",
        [".ppt"] = "powerpoint", [".pptx"] = "powerpoint",
        [".txt"] = "notepad", [".md"] = "notepad", [".log"] = "notepad",
        [".mp3"] = "medienwiedergabe", [".wav"] = "medienwiedergabe", [".flac"] = "medienwiedergabe", [".m4a"] = "medienwiedergabe",
    };

    static IconService() => ReloadAssets();

    public static string Normalize(string s) => new(s.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    /// <summary>Durchsucht alle Icon-Ordner. Später genannte Ordner haben Vorrang.</summary>
    public static void ReloadAssets()
    {
        var index = new Dictionary<string, string>();
        var dirs = new[]
        {
            AppPaths.BundledAssetsDir is { } b ? Path.Combine(b, "icons") : null,
            Path.Combine(AppPaths.AppleIconsDir, "Icons"),
            Path.Combine(AppPaths.UserAssetsDir, "icons"),
        };
        foreach (var dir in dirs)
        {
            if (dir is null || !Directory.Exists(dir)) continue;
            foreach (var file in Directory.EnumerateFiles(dir, "*.*", SearchOption.AllDirectories))
                if (ImageExtensions.Contains(Path.GetExtension(file).ToLowerInvariant()))
                    index[Normalize(Path.GetFileNameWithoutExtension(file))] = file;
        }
        _assets = index;
        Cache.Clear();
        FileCache.Clear();
        Log.Info($"Icon-Assets geladen: {index.Count} Datei(en).");
    }

    public static int AssetCount => _assets.Count;

    public static string? FindAsset(string key, params string?[] extraNames)
    {
        var names = new List<string>();
        foreach (var candidate in new[] { key }.Concat(extraNames))
        {
            if (string.IsNullOrWhiteSpace(candidate)) continue;
            if (Aliases.TryGetValue(candidate!, out var a)) names.AddRange(a);
            names.Add(candidate!);
        }
        foreach (var n in names)
        {
            var normalized = Normalize(n);
            if (normalized.Length > 0 && _assets.TryGetValue(normalized, out var path)) return path;
        }
        return null;
    }

    /// <summary>Arbeit auf dem Icon-Thread ausführen (für Windows-Shell-Aufrufe).</summary>
    public static Task<T> RunSta<T>(Func<T> work) => Worker.Run(work);

    /// <summary>Gibt Symbole von Dateien frei, wenn kein Finder mehr offen ist.</summary>
    public static void TrimFileIcons() => FileCache.Clear();
    public static int FileIconCount => FileCache.Count;

    private static ImageSource? Shell(string path, int size, bool iconOnly)
    {
        if (ShellImages.Get(path, size, iconOnly) is not { } d) return null;
        var bmp = BitmapSource.Create(d.width, d.height, 96, 96, PixelFormats.Pbgra32, null, d.pixels, d.width * 4);
        bmp.Freeze();
        return bmp;
    }

    private static ImageSource? AssetIcon(string file)
    {
        var img = LoadImageFile(file, 256);
        return img is BitmapSource b ? IconArt.MaskIcon(b) : img;
    }

    public static Task<ImageSource?> GetIcon(string key, string? shellPath, int sizePx, params string?[] names) =>
        Cache.GetOrAdd($"{key}|{shellPath}", _ => Worker.Run<ImageSource?>(() =>
        {
            if (FindAsset(key, names) is { } a && AssetIcon(a) is { } img) return img;
            if (string.IsNullOrEmpty(shellPath)) return null;
            return CleanShellIcon(shellPath);
        }));

    public static Task<ImageSource?> GetAppIcon(DockApp app) =>
        Cache.GetOrAdd($"app|{app.Id}|{(app.Id == AppCatalog.Calendar ? DateTime.Today.DayOfYear : 0)}", _ => Worker.Run<ImageSource?>(() =>
        {
            if (FindAsset(app.IconKey, app.Name) is { } a && AssetIcon(a) is { } img) return img;
            if (app.Id == AppCatalog.Finder) return IconArt.Finder();
            if (app.Id == AppCatalog.Calendar) return IconArt.Calendar(DateTime.Today);
            if (app.Id == AppCatalog.Settings)
                return IconArt.GlassDesk(FindAsset("glassdesk:logo") is { } logo ? LoadImageFile(logo, 256) : null);
            if (app.IconShellPath is null) return null;
            return CleanShellIcon(app.IconShellPath);
        }));

    /// <summary>Programmsymbol ohne den weißen Rahmen, den Windows um kleine Symbole zieht.</summary>
    private static ImageSource? CleanShellIcon(string path)
    {
        var icon = Shell(path, 128, iconOnly: true);
        if (icon is BitmapSource big && IconArt.HasThinFrame(big)) icon = Shell(path, 48, iconOnly: true) ?? icon;
        return icon is null ? null : IconArt.AppIcon(icon);
    }

    public static Task<ImageSource?> GetStartIcon() => Cache.GetOrAdd("start", _ => Worker.Run<ImageSource?>(() =>
        FindAsset("glassdesk:start") is { } a && AssetIcon(a) is { } img ? img : IconArt.StartButton()));
    public static Task<ImageSource?> GetDriveIcon(bool removable) => Cache.GetOrAdd($"drive|{removable}", _ => Worker.Run<ImageSource?>(() => IconArt.Drive(removable)));

    /// <summary>Papierkorb – im dunklen Erscheinungsbild die dunkle Fassung, wenn vorhanden.</summary>
    public static Task<ImageSource?> GetTrashIcon(bool full)
    {
        bool dark = GlassDesk.Design.Theming.ThemeManager.IsDark;
        return Cache.GetOrAdd($"trash|{full}|{dark}", _ => Worker.Run<ImageSource?>(() =>
        {
            var file = (dark ? FindAsset(full ? "glassdesk:trashfulldark" : "glassdesk:trashdark") : null) ?? FindAsset(full ? "glassdesk:trashfull" : "glassdesk:trash");
            return file is not null && LoadImageFile(file, 256) is BitmapSource img ? IconArt.AppIcon(img) : IconArt.Trash(full);
        }));
    }

    /// <summary>Symbol für Datei oder Ordner (Desktop und Finder).</summary>
    public static Task<ImageSource?> GetFileIcon(string path, bool isFolder)
    {
        var name = Path.GetFileName(path.TrimEnd('\\'));
        if (isFolder) return Cache.GetOrAdd($"folder|{FolderKey(name)}", _ => Worker.Run<ImageSource?>(() =>
        {
            // Downloads, Dokumente, Bilder … bekommen wie auf dem Mac ihr eigenes Ordnersymbol
            var special = FolderKey(name) switch
            {
                "Downloads" => "folderdownloads",
                "Dokumente" or "Documents" => "folderdocuments",
                "Bilder" or "Pictures" or "Images" => "folderpictures",
                "Musik" or "Music" => "foldermusic",
                "Videos" => "foldermovies",
                "Desktop" => "folderdesktop",
                _ => null,
            };
            var file = (special is null ? null : FindAsset(special)) ?? FindAsset("folder");
            return file is not null && LoadImageFile(file, 256) is { } img ? img : IconArt.Folder(name);
        }));

        var ext = Path.GetExtension(path).ToLowerInvariant();
        bool perFile = ext is ".lnk" or ".exe" or ".url" or ".appref-ms" || PhotoExtensions.Contains(ext) || ThumbExtensions.Contains(ext);
        if (!perFile) return Cache.GetOrAdd($"doc|{ext}", _ => Worker.Run<ImageSource?>(() => BuildDocument(path, ext)));

        return FileCache.GetOrAdd($"{path}|{SafeWriteTime(path)}", _ => Files.Run<ImageSource?>(() =>
        {
            try { return BuildFileIcon(path, ext); }
            catch (Exception ex) { Log.Warn($"Symbol nicht erzeugbar: {path}", ex); return BuildDocument(path, ext); }
        }));
    }

    private static string FolderKey(string name) => name is "Downloads" or "Dokumente" or "Documents" or "Bilder" or "Pictures" or "Images" or "Musik" or "Music" or "Videos" or "Desktop" or "OneDrive" ? name : "";

    private static ImageSource? BuildDocument(string path, string ext)
    {
        ImageSource? app = null;
        if (DocumentApps.TryGetValue(ext, out var key) && FindAsset(key) is { } a) app = AssetIcon(a);
        app ??= File.Exists(path) ? Shell(path, 96, iconOnly: true) : null;
        return IconArt.Document(ext, app);
    }

    private static ImageSource? BuildFileIcon(string path, string ext)
    {
        var baseName = Path.GetFileNameWithoutExtension(path);
        if (ext == ".lnk")
        {
            var target = AppCatalog.ResolveShortcut(path);
            if (target is not null && Directory.Exists(target)) return IconArt.Folder(Path.GetFileName(target.TrimEnd('\\')));
            if (FindAsset(target is null ? baseName : Path.GetFileNameWithoutExtension(target), baseName) is { } a && AssetIcon(a) is { } ai) return ai;
            return CleanShellIcon(target is not null && File.Exists(target) ? target : path) ?? CleanShellIcon(path) ?? BuildDocument(path, ext);
        }
        if (ext is ".exe" or ".url" or ".appref-ms")
        {
            if (FindAsset(baseName) is { } a && AssetIcon(a) is { } ai) return ai;
            return CleanShellIcon(path) ?? BuildDocument(path, ext);
        }
        // Nur-online-Dateien (OneDrive) nicht herunterladen, nur fürs Symbol: dann das Vorschaubild von Windows nehmen
        if (PhotoExtensions.Contains(ext) && !IsCloudOnly(path) && LoadOriented(path, 128) is { } photo) return IconArt.Photo(photo);
        if (Shell(path, 128, iconOnly: false) is BitmapSource thumb) return IconArt.Photo(thumb);
        return BuildDocument(path, ext);
    }

    public static Task<ImageSource?> GetAppsFolderIcon(string target, string name) =>
        Cache.GetOrAdd($"apps|{target}", _ => Worker.Run<ImageSource?>(() =>
        {
            if (FindAsset(name) is { } a && AssetIcon(a) is { } img) return img;
            return CleanShellIcon(target);
        }));

    public static Task<ImageSource?> GetThumbnail(string path, int sizePx) => Files.Run<ImageSource?>(() => LoadOriented(path, sizePx));

    private static bool IsCloudOnly(string path)
    {
        try { return ((int)File.GetAttributes(path) & (0x400000 /*RECALL_ON_DATA_ACCESS*/ | 0x1000 /*OFFLINE*/)) != 0; }
        catch { return false; }
    }

    private static long SafeWriteTime(string path) { try { return File.GetLastWriteTimeUtc(path).Ticks; } catch { return 0; } }

    /// <summary>Lädt ein Foto richtig herum (beachtet die Drehung aus den Kameradaten).</summary>
    public static BitmapSource? LoadOriented(string path, int width)
    {
        try
        {
            ushort orientation = 1;
            using (var fs = File.OpenRead(path))
            {
                var dec = BitmapDecoder.Create(fs, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                if (dec.Frames[0].Metadata is BitmapMetadata m && m.ContainsQuery("System.Photo.Orientation") && m.GetQuery("System.Photo.Orientation") is ushort o) orientation = o;
            }
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.UriSource = new Uri(path, UriKind.Absolute);
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bmp.DecodePixelWidth = width;
            bmp.EndInit();
            bmp.Freeze();
            if (orientation <= 1) return bmp;
            var t = new TransformGroup();
            if (orientation is 2 or 4 or 5 or 7) t.Children.Add(new ScaleTransform(-1, 1));
            double angle = orientation switch { 3 or 4 => 180, 5 or 6 => 90, 7 or 8 => 270, _ => 0 };
            if (angle != 0) t.Children.Add(new RotateTransform(angle));
            var rotated = new TransformedBitmap(bmp, t);
            rotated.Freeze();
            return rotated;
        }
        catch (Exception) { return null; }
    }

    public static ImageSource? LoadImageFile(string path, int sizePx)
    {
        try
        {
            if (Path.GetExtension(path).Equals(".ico", StringComparison.OrdinalIgnoreCase))
            {
                using var fs = File.OpenRead(path);
                var dec = new IconBitmapDecoder(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                var best = dec.Frames.OrderByDescending(f => f.PixelWidth).First();
                best.Freeze();
                return best;
            }
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.UriSource = new Uri(path, UriKind.Absolute);
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = sizePx;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch (Exception ex)
        {
            Log.Warn($"Bild konnte nicht geladen werden: {path}", ex);
            return null;
        }
    }
}
