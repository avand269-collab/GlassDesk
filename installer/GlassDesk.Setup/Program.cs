using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using Microsoft.Win32;

namespace GlassDesk.Setup;

/// <summary>
/// GlassDesk-Installation für den aktuellen Benutzer.
/// Alles passiert hier im Programm selbst: keine Skripte, keine versteckten Konsolen, keine Adminrechte.
/// Es wird nur in den eigenen Ordner (%LocalAppData%\Programs\GlassDesk), ins Startmenü und in den
/// Uninstall-Eintrag des Benutzers geschrieben.
/// </summary>
internal static class Program
{
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\GlassDesk";
    private const string Version = "0.7.4-beta";

    [STAThread]
    private static int Main()
    {
        Application.EnableVisualStyles();
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        using var wizard = new SetupWizard();
        Application.Run(wizard);
        return wizard.ExitCode;
    }

    /// <summary>Die eigentliche Installation (läuft im Hintergrund, der Assistent zeigt den Fortschritt).</summary>
    internal static string Install(string lang, string device, Action<string> progress)
    {
        var t = Texts.For(lang);
        string target = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "GlassDesk");
        progress(t.StepStop);
        StopRunningGlassDesk();

        // Alte Version im eigenen Programmordner ersetzen
        progress(t.StepCopy);
        if (Directory.Exists(target))
            foreach (var entry in new DirectoryInfo(target).EnumerateFileSystemInfos())
            {
                // Die Einstellungsdatei bleibt – nach dem Update ist alles wie vorher eingestellt
                if (entry.Name.Equals("Einstellungen.json", StringComparison.OrdinalIgnoreCase)) continue;
                if (entry is DirectoryInfo d) d.Delete(recursive: true); else entry.Delete();
            }
        Directory.CreateDirectory(target);

        using (var zip = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.zip")
                         ?? throw new InvalidOperationException("Installationsdaten fehlen."))
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Read))
            archive.ExtractToDirectory(target, overwriteFiles: true);

        progress(t.StepShortcuts);
        CreateShortcuts(target, t);
        RegisterUninstall(target, lang);
        // PC oder Laptop: GlassDesk blendet danach nur die passenden Einstellungen ein
        // (steht im Deinstallations-Eintrag – wird beim Entfernen mit gelöscht)
        using (var key = Registry.CurrentUser.CreateSubKey(UninstallKey))
        {
            key.SetValue("DeviceType", device);
            // Zustimmung zu den Nutzungsbedingungen (Fassung|Zeitpunkt) – ohne sie startet GlassDesk nicht
            key.SetValue("TermsAccepted", $"1|{DateTime.Now:O}");
        }
        return target;
    }

    internal static bool HasDesktopRuntime()
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet", "shared", "Microsoft.WindowsDesktop.App");
        return Directory.Exists(dir) && Directory.EnumerateDirectories(dir, "10.*").Any();
    }

    /// <summary>Eine laufende Version bitten, sich zu beenden (dabei stellt sie Windows selbst wieder her).</summary>
    private static void StopRunningGlassDesk()
    {
        try
        {
            using var ev = EventWaitHandle.OpenExisting(@"Local\GlassDesk.Shutdown");
            ev.Set();
        }
        catch (WaitHandleCannotBeOpenedException) { return; }
        for (int i = 0; i < 40 && Process.GetProcessesByName("GlassDesk").Length > 0; i++) Thread.Sleep(200);
        // Der Absturzschutz endet gleich nach GlassDesk; erst dann ist seine Datei frei
        for (int i = 0; i < 25 && Process.GetProcessesByName("GlassDesk.Recovery").Length > 0; i++) Thread.Sleep(200);
    }

    private static void CreateShortcuts(string target, Texts t)
    {
        string menu = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "GlassDesk");
        if (Directory.Exists(menu)) foreach (var old in Directory.EnumerateFiles(menu, "*.lnk")) File.Delete(old);
        Directory.CreateDirectory(menu);
        Shortcut(Path.Combine(menu, "GlassDesk.lnk"), Path.Combine(target, "GlassDesk.exe"), target);
        Shortcut(Path.Combine(menu, t.Recovery + ".lnk"), Path.Combine(target, "GlassDesk.Recovery.exe"), target);
    }

    private static void Shortcut(string link, string exe, string workDir)
    {
        var type = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("Verknüpfungen nicht möglich.");
        dynamic shell = Activator.CreateInstance(type)!;
        try
        {
            dynamic s = shell.CreateShortcut(link);
            s.TargetPath = exe;
            s.WorkingDirectory = workDir;
            s.Save();
        }
        finally { System.Runtime.InteropServices.Marshal.ReleaseComObject(shell); }
    }

    private static void RegisterUninstall(string target, string lang)
    {
        using var key = Registry.CurrentUser.CreateSubKey(UninstallKey);
        key.SetValue("DisplayName", "GlassDesk (Beta)");
        key.SetValue("DisplayVersion", Version);
        key.SetValue("Publisher", "Avand");
        key.SetValue("InstallLocation", target);
        key.SetValue("DisplayIcon", Path.Combine(target, "GlassDesk.exe"));
        key.SetValue("URLInfoAbout", "https://github.com/avand269-collab/GlassDesk");
        key.SetValue("Language", lang);
        key.SetValue("UninstallString", $"\"{Path.Combine(target, "GlassDesk.Recovery.exe")}\" --uninstall");
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
    }

}

internal sealed record Texts(string Welcome, string Intro, string NoRuntime, string Device, string DeviceHint, string Pc, string PcSub, string Laptop, string LaptopSub,
    string Install, string Installing, string StepStop, string StepCopy, string StepShortcuts, string Done, string DoneSub, string Start, string Close, string Failed, string Recovery, string Download, string Back)
{
    public static Texts For(string lang) => lang == "en"
        ? new("Welcome to GlassDesk",
              "GlassDesk puts a Mac-style menu bar, Dock, Finder, Spotlight and widgets on top of Windows.\n\nThis is a beta. When GlassDesk exits, Windows is set back exactly the way it was. Emergency exit at any time: Ctrl+Alt+Shift+Q",
              "GlassDesk needs the free .NET 10 Desktop Runtime from Microsoft. Install it, then run this setup again.",
              "What kind of computer is this?", "GlassDesk only shows the settings that fit your device. You can change this later in Settings → General.",
              "Desktop PC", "Monitor, keyboard and mouse – no battery", "Laptop", "Battery, Wi-Fi and built-in display",
              "Install", "Installing …", "Closing a running GlassDesk …", "Copying files …", "Creating Start menu entries …",
              "GlassDesk is ready", "Installed for your user account – no admin rights, nothing changed in Windows itself.", "Start GlassDesk", "Close",
              "The installation failed:", "GlassDesk Recovery", "Download .NET 10", "Back")
        : new("Willkommen bei GlassDesk",
              "GlassDesk legt eine Menüleiste, ein Dock, einen Finder, Spotlight und Widgets im Mac-Stil über Windows.\n\nDas ist eine Beta. Beim Beenden wird Windows wieder genau so eingestellt wie vorher. Not-Aus jederzeit: Strg+Alt+Shift+Q",
              "GlassDesk braucht die kostenlose .NET 10 Desktop Runtime von Microsoft. Installiere sie und starte das Setup danach erneut.",
              "Was für ein Computer ist das?", "GlassDesk zeigt dann nur die Einstellungen, die zu deinem Gerät passen. Ändern kannst du das später unter Einstellungen → Allgemein.",
              "Desktop-PC", "Monitor, Tastatur und Maus – kein Akku", "Laptop", "Akku, WLAN und eingebauter Bildschirm",
              "Installieren", "Wird installiert …", "Laufendes GlassDesk wird beendet …", "Dateien werden kopiert …", "Startmenü-Einträge werden angelegt …",
              "GlassDesk ist bereit", "Für dein Benutzerkonto installiert – ohne Adminrechte, an Windows selbst wurde nichts verändert.", "GlassDesk starten", "Schließen",
              "Die Installation ist fehlgeschlagen:", "GlassDesk Wiederherstellung", ".NET 10 herunterladen", "Zurück");
}
