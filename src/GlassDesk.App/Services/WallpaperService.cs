using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using GlassDesk.Core;
using GlassDesk.Design.Controls;
using GlassDesk.Design.Theming;

namespace GlassDesk.App.Services;

public sealed record WallpaperImages(BitmapSource Sharp, BitmapSource Blurred, BitmapSource Soft)
{
    /// <summary>Liquid Glass bleibt klar und bricht Details; normales Glas ist stark matt.</summary>
    public BitmapSource Glass => ThemeManager.LiquidGlass ? Soft : Blurred;
}

/// <summary>
/// Erzeugt das Hintergrundbild pro Monitor – scharf für den Desktop und stark
/// weichgezeichnet für Dock, Widgets und Menüs (Glas-Effekt ohne Rechenlast).
/// </summary>
public static class WallpaperService
{
    private static readonly string[] Extensions = [".jpg", ".jpeg", ".png", ".bmp", ".webp", ".tif", ".tiff", ".heic", ".jxr"];
    private static readonly Dictionary<string, WallpaperImages> Cache = new();

    public static event Action? Changed;

    private static IEnumerable<string> WallpaperDirs()
    {
        yield return Path.Combine(AppPaths.UserAssetsDir, "wallpapers");
        yield return Path.Combine(AppPaths.AppleIconsDir, "Macos hintergrund bilder");
        if (AppPaths.BundledAssetsDir is { } b) yield return Path.Combine(b, "wallpapers");
    }

    public static string? ResolvePath(DesktopSettings s)
    {
        // Wallpaper Engine: dessen Vorschaubild färbt die Glasflächen passend ein
        if (s.WallpaperSource == "WallpaperEngine" && WallpaperEngine.IsRunning && WallpaperEngine.CurrentPreview is { } preview) return preview;
        if (!string.IsNullOrWhiteSpace(s.WallpaperPath) && File.Exists(s.WallpaperPath)) return s.WallpaperPath;
        var all = AvailableWallpapers().ToList();
        // Ein Bild mit "STANDARD" im Namen (auch "STANDART") gilt als Standardbild
        return all.FirstOrDefault(f => Path.GetFileName(f).StartsWith("STANDAR", StringComparison.OrdinalIgnoreCase))
            ?? all.OrderBy(f => f, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
    }

    /// <summary>
    /// Lesbarer Name aus dem Dateinamen: ohne STANDARD-Markierung, Auflösung, Nummern und „macos“,
    /// z. B. „STANDARTmacos-tahoe-beach-6016x3384-24081.jpg“ → „Tahoe Beach“. Die Datei selbst bleibt unverändert.
    /// </summary>
    public static string DisplayName(string file)
    {
        var raw = Path.GetFileNameWithoutExtension(file);
        raw = System.Text.RegularExpressions.Regex.Replace(raw, "^STANDAR[DT]", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        var words = raw.Split(['-', '_', ' ', '.'], StringSplitOptions.RemoveEmptyEntries)
            .Where(w => !w.Equals("macos", StringComparison.OrdinalIgnoreCase) && !w.Equals("wallpaper", StringComparison.OrdinalIgnoreCase)
                && !System.Text.RegularExpressions.Regex.IsMatch(w, @"^\d+(x\d+)?k?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            .Select(w => char.ToUpperInvariant(w[0]) + w[1..].ToLowerInvariant())
            .ToList();
        return words.Count > 0 ? string.Join(" ", words) : Path.GetFileNameWithoutExtension(file);
    }

    public static IEnumerable<string> AvailableWallpapers()
    {
        foreach (var dir in WallpaperDirs().Where(Directory.Exists))
            foreach (var f in Directory.EnumerateFiles(dir).Where(f => Extensions.Contains(Path.GetExtension(f).ToLowerInvariant())))
                yield return f;
    }

    public static void SetWallpaper(string? path)
    {
        App.Settings.Desktop.WallpaperPath = path;
        App.SaveSettings();
        Cache.Clear();
        Changed?.Invoke();
    }

    public static void Invalidate()
    {
        Cache.Clear();
        Changed?.Invoke();
    }

    /// <summary>Bilder für einen Monitor in Pixelgröße. Muss im UI-Thread aufgerufen werden.</summary>
    public static WallpaperImages Get(int widthPx, int heightPx)
    {
        var path = ResolvePath(App.Settings.Desktop);
        var key = $"{path}|{widthPx}x{heightPx}|{ThemeManager.IsDark}";
        if (Cache.TryGetValue(key, out var cached)) return cached;

        BitmapSource sharp;
        try
        {
            sharp = path is null ? RenderDefault(widthPx, heightPx) : RenderFile(path, widthPx, heightPx);
        }
        catch (Exception ex)
        {
            Log.Error($"Hintergrundbild konnte nicht geladen werden: {path}", ex);
            sharp = RenderDefault(widthPx, heightPx);
        }

        var blurred = RenderBlurred(sharp, 240, 9);
        var soft = RenderBlurred(sharp, 720, 2);
        var result = new WallpaperImages(sharp, blurred, soft);
        // Alte Fassungen desselben Monitors nicht im Speicher behalten
        foreach (var old in Cache.Keys.Where(k => k.Contains($"|{widthPx}x{heightPx}|")).ToList()) Cache.Remove(old);
        Cache[key] = result;
        return result;
    }

    private static BitmapSource RenderFile(string path, int w, int h)
    {
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.UriSource = new Uri(path, UriKind.Absolute);
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        // Nur so groß dekodieren wie nötig (spart viel Arbeitsspeicher bei 4K/8K-Bildern).
        double aspect = 16.0 / 9;
        using (var fs = File.OpenRead(path))
        {
            var frame = BitmapDecoder.Create(fs, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
            aspect = (double)frame.PixelWidth / Math.Max(1, frame.PixelHeight);
        }
        bmp.DecodePixelWidth = (int)Math.Ceiling(Math.Max(w, h * aspect));
        bmp.EndInit();
        bmp.Freeze();

        var image = new Image { Source = bmp, Stretch = Stretch.UniformToFill };
        return Render(image, w, h, w, h);
    }

    private static BitmapSource RenderDefault(int w, int h)
    {
        // Das Vektor-Motiv ist ohnehin weich – halbe Auflösung reicht und rendert viel schneller.
        int rw = Math.Max(1, w / 2), rh = Math.Max(1, h / 2);
        return Render(new DefaultWallpaper(), rw, rh, rw, rh);
    }

    private static BitmapSource RenderBlurred(BitmapSource sharp, int target, double radius)
    {
        // Klein rechnen + weichzeichnen: sieht beim Hochskalieren wie starker Blur aus, kostet aber fast nichts.
        double scale = (double)target / Math.Max(sharp.PixelWidth, sharp.PixelHeight);
        int w = Math.Max(8, (int)(sharp.PixelWidth * scale)), h = Math.Max(8, (int)(sharp.PixelHeight * scale));
        var image = new Image
        {
            Source = sharp,
            Stretch = Stretch.Fill,
            Margin = new Thickness(-12), // Ränder überdecken, damit sie beim Weichzeichnen nicht dunkel werden
            Effect = new BlurEffect { Radius = radius, KernelType = KernelType.Gaussian },
        };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        return Render(image, w, h, w, h);
    }

    private static BitmapSource Render(FrameworkElement element, double width, double height, int pxW, int pxH)
    {
        var host = new Grid { Width = width, Height = height, ClipToBounds = true, Background = Brushes.Black };
        host.Children.Add(element);
        host.Measure(new Size(width, height));
        host.Arrange(new Rect(0, 0, width, height));
        host.UpdateLayout();
        var rtb = new RenderTargetBitmap(pxW, pxH, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(host);
        rtb.Freeze();
        return rtb;
    }
}
