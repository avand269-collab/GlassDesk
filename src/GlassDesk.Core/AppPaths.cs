namespace GlassDesk.Core;

/// <summary>Zentrale Pfade und Namen. Einstellungen liegen in %AppData%\GlassDesk,
/// Logs in %LocalAppData%\GlassDesk\logs, eigene Assets in %UserProfile%\GlassDesk\Assets.</summary>
public static class AppPaths
{
    public const string AppName = "GlassDesk";
    public const string MainProcessName = "GlassDesk";
    public const string RecoveryExeName = "GlassDesk.Recovery.exe";
    public const string ShutdownEventName = @"Local\GlassDesk.Shutdown";
    public const string SingleInstanceMutexName = @"Local\GlassDesk.SingleInstance";
    public const string AutostartValueName = "GlassDesk";

    public static string ProcessTag { get; set; } = "app";

    public static string RoamingDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppName);

    public static string LocalDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppName);

    public static string LogDir => Path.Combine(LocalDir, "logs");
    public static string SettingsFile => Path.Combine(RoamingDir, "settings.json");
    public static string SnapshotFile => Path.Combine(RoamingDir, "windows-original-state.json");
    public static string BackupDir => Path.Combine(RoamingDir, "backups");

    /// <summary>Programmordner der Installation.</summary>
    public static string InstallDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", AppName);

    /// <summary>Name der Einstellungsdatei im Programmordner – Setup und Deinstallation lassen sie stehen.</summary>
    public const string KeptSettingsName = "Einstellungen.json";

    /// <summary>
    /// Zweite Kopie der Einstellungen im Programmordner. Sie bleibt beim Deinstallieren und
    /// Neuinstallieren erhalten, damit danach alles wieder wie vorher eingestellt ist.
    /// </summary>
    public static string KeptSettingsFile => Path.Combine(InstallDir, KeptSettingsName);

    /// <summary>Hier legt der Benutzer eigene Icons, Hintergründe und Schriften ab.</summary>
    public static string UserAssetsDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), AppName, "Assets");

    /// <summary>Mitgelieferte Standard-Assets (neben der .exe oder im Repository).</summary>
    public static string? BundledAssetsDir
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (int i = 0; i < 6 && dir is not null; i++, dir = dir.Parent)
            {
                var candidate = Path.Combine(dir.FullName, "assets");
                if (Directory.Exists(candidate)) return candidate;
            }
            return null;
        }
    }

    /// <summary>Icons und Hintergründe, die der Benutzer auf dem Schreibtisch gesammelt hat.</summary>
    public static string AppleIconsDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Apple icons");

    public static string RecoveryExePath => Path.Combine(AppContext.BaseDirectory, RecoveryExeName);
}
