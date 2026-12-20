using System.IO;
using GlassDesk.Core;
using Windows.Storage;
using Windows.System.UserProfile;

namespace GlassDesk.App.Services;

/// <summary>
/// Sperrbildschirm-Bild von Windows über die offizielle Windows-Funktion setzen (nur das Bild, kein Eingriff
/// in die Anmeldung). Das ursprüngliche Bild wird vorher gesichert und lässt sich jederzeit zurückholen.
/// Diese Einstellung bleibt auch nach dem Beenden von GlassDesk – sie soll ja beim PC-Start zu sehen sein.
/// </summary>
public static class LockScreenService
{
    private static string Original => Path.Combine(AppPaths.BackupDir, "sperrbildschirm-original.jpg");
    private static string Current => Path.Combine(AppPaths.RoamingDir, "sperrbildschirm.jpg");
    public static bool HasOriginal => File.Exists(Original);

    /// <summary>Bild von Wallpaper Engine (Hauptmonitor) als Sperrbildschirm setzen.</summary>
    public static async Task<string?> ApplyWallpaperEngineAsync()
    {
        var preview = WallpaperEngine.PreviewImage(PrimaryIndex());
        if (preview is null) return "Kein Bild von Wallpaper Engine gefunden.";
        try
        {
            await BackupOriginalAsync();
            Directory.CreateDirectory(AppPaths.RoamingDir);
            File.Copy(preview, Current, overwrite: true);
            var file = await StorageFile.GetFileFromPathAsync(Current);
            await LockScreen.SetImageFileAsync(file);
            Log.Info($"Sperrbildschirm-Bild gesetzt: {Path.GetFileName(Path.GetDirectoryName(preview))}");
            return null;
        }
        catch (Exception ex)
        {
            Log.Warn("Sperrbildschirm-Bild konnte nicht gesetzt werden", ex);
            return ex.Message;
        }
    }

    /// <summary>Das vorherige Sperrbildschirm-Bild zurückholen.</summary>
    public static async Task<string?> RestoreAsync()
    {
        if (!HasOriginal) return "Es gibt kein gesichertes Originalbild.";
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(Original);
            await LockScreen.SetImageFileAsync(file);
            Log.Info("Ursprüngliches Sperrbildschirm-Bild wiederhergestellt.");
            return null;
        }
        catch (Exception ex)
        {
            Log.Warn("Sperrbildschirm-Bild konnte nicht zurückgesetzt werden", ex);
            return ex.Message;
        }
    }

    /// <summary>Nur einmal sichern – sonst würde später das GlassDesk-Bild als „Original“ gespeichert.</summary>
    private static async Task BackupOriginalAsync()
    {
        if (HasOriginal) return;
        Directory.CreateDirectory(AppPaths.BackupDir);
        using var stream = LockScreen.GetImageStream();
        if (stream is null) return;
        using var input = stream.AsStreamForRead();
        using var output = File.Create(Original);
        await input.CopyToAsync(output);
    }

    /// <summary>Wallpaper Engine zählt die Monitore wie Windows; der Hauptmonitor ist meist „Monitor0“.</summary>
    private static int PrimaryIndex()
    {
        var all = GlassDesk.Interop.Monitors.All();
        for (int i = 0; i < all.Count; i++) if (all[i].IsPrimary) return i;
        return 0;
    }
}
