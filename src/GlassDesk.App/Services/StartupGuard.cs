using System.IO;
using System.Windows.Input;
using GlassDesk.Core;

namespace GlassDesk.App.Services;

/// <summary>
/// Sicherer Start mit Windows: GlassDesk lädt die Oberfläche nicht, wenn Windows im abgesicherten Modus
/// läuft oder die letzten Starts nicht fertig geworden sind (Absturz, Hänger, PC ging dabei aus).
/// Dann gibt es nur das Symbol im Infobereich – Windows bleibt unverändert.
/// Es wird nichts an Boot- oder BIOS-Einstellungen verändert; das ist nur der Autostart dieses Benutzers.
/// </summary>
public static class StartupGuard
{
    private static string Marker => Path.Combine(AppPaths.LocalDir, "start-laeuft.txt");
    private const int MaxFailedStarts = 2;

    /// <summary>Grund, die Oberfläche nicht zu laden – oder null, wenn alles gut aussieht.</summary>
    public static string? Check()
    {
        try
        {
            if (System.Windows.Forms.SystemInformation.BootMode != System.Windows.Forms.BootMode.Normal)
                return "Windows läuft im abgesicherten Modus.";
        }
        catch (Exception) { }
        int failed = FailedStarts();
        if (failed >= MaxFailedStarts) return $"Die letzten {failed} Starts sind nicht fertig geworden.";
        return null;
    }

    private static int FailedStarts()
    {
        try { return File.Exists(Marker) && int.TryParse(File.ReadAllText(Marker).Trim(), out var n) ? n : 0; }
        catch (Exception) { return 0; }
    }

    /// <summary>Vor dem Aufbau der Oberfläche: Zähler hochsetzen. Klappt der Start, wird er wieder gelöscht.</summary>
    public static void MarkStarting()
    {
        try { Directory.CreateDirectory(AppPaths.LocalDir); File.WriteAllText(Marker, (FailedStarts() + 1).ToString()); }
        catch (Exception ex) { Log.Warn("Startzähler nicht geschrieben – der Schutz vor Startschleifen fehlt diesmal", ex); }
    }

    /// <summary>GlassDesk läuft stabil bzw. wurde sauber beendet.</summary>
    public static void MarkOk()
    {
        try { if (File.Exists(Marker)) File.Delete(Marker); }
        catch (Exception ex) { Log.Warn("Startzähler nicht zurückgesetzt", ex); }
    }

    /// <summary>
    /// Kurz warten, bis Windows fertig hochgefahren ist. Wer währenddessen Shift drückt, bekommt den
    /// abgesicherten Start. Gibt true zurück, wenn Shift gedrückt wurde.
    /// </summary>
    public static bool Wait(int seconds)
    {
        var end = DateTime.UtcNow.AddSeconds(Math.Clamp(seconds, 0, 60));
        while (DateTime.UtcNow < end)
        {
            if (Keyboard.IsKeyDown(Key.LeftShift) || Keyboard.IsKeyDown(Key.RightShift)) return true;
            Thread.Sleep(200);
        }
        return false;
    }
}
