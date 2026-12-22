using System.Diagnostics;
using System.IO;
using System.Windows;
using GlassDesk.Core;
using Microsoft.Win32;

namespace GlassDesk.Recovery;

/// <summary>
/// Entfernt GlassDesk. Windows wird zuerst wiederhergestellt; Einstellungen, Kalender und eigene Icons bleiben.
/// Entfernt werden nur: der Programmordner, die Startmenü-Verknüpfungen, der Autostart-Eintrag und der
/// Uninstall-Eintrag von GlassDesk.
/// </summary>
internal static class Uninstaller
{
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\GlassDesk";

    public static int Run()
    {
        bool en = (Registry.CurrentUser.OpenSubKey(UninstallKey)?.GetValue("Language") as string) == "en";
        if (MessageBox.Show(en ? "Really uninstall GlassDesk?" : "GlassDesk wirklich deinstallieren?", "GlassDesk",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return 0;

        // 1. Laufendes GlassDesk bitten, sich zu beenden (stellt dabei Windows wieder her)
        try
        {
            using var ev = EventWaitHandle.OpenExisting(@"Local\GlassDesk.Shutdown");
            ev.Set();
            for (int i = 0; i < 40 && Process.GetProcessesByName("GlassDesk").Length > 0; i++) Thread.Sleep(200);
        }
        catch (WaitHandleCannotBeOpenedException) { }

        // 2. Sicherheitshalber Windows-Originalzustand wiederherstellen
        try { WindowsStateService.EndSession(); } catch (Exception ex) { Log.Error("Wiederherstellung beim Deinstallieren", ex); }

        // 3. Einträge entfernen
        try { Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", writable: true)?.DeleteValue("GlassDesk", throwOnMissingValue: false); } catch (Exception ex) { Log.Error("Autostart-Eintrag nicht entfernt", ex); }
        try
        {
            var menu = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "GlassDesk");
            if (Directory.Exists(menu)) Directory.Delete(menu, recursive: true);
        }
        catch (Exception) { }
        string? folder = Registry.CurrentUser.OpenSubKey(UninstallKey)?.GetValue("InstallLocation") as string;
        try { Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, throwOnMissingSubKey: false); } catch (Exception) { }

        // 4. Programmordner leeren. Dieses Programm läuft selbst aus dem Ordner, deshalb erst, nachdem es
        //    sich beendet hat. Nur der eigene GlassDesk-Ordner – und die Einstellungsdatei bleibt stehen,
        //    damit nach einer neuen Installation alles wieder wie vorher eingestellt ist.
        string expected = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "GlassDesk");
        folder ??= AppContext.BaseDirectory.TrimEnd('\\');
        if (string.Equals(Path.GetFullPath(folder).TrimEnd('\\'), expected, StringComparison.OrdinalIgnoreCase))
        {
            string keep = AppPaths.KeptSettingsName;
            string cmd = File.Exists(Path.Combine(expected, keep))
                ? $"/c timeout /t 2 /nobreak >nul & (for /d %d in (\"{expected}\\*\") do @rmdir /s /q \"%d\") & (for %f in (\"{expected}\\*\") do @if /i not \"%~nxf\"==\"{keep}\" del /f /q \"%f\")"
                : $"/c timeout /t 2 /nobreak >nul & rmdir /s /q \"{expected}\"";
            Process.Start(new ProcessStartInfo("cmd.exe", cmd)
            { CreateNoWindow = true, UseShellExecute = false })?.Dispose();
        }

        MessageBox.Show(en ? "GlassDesk has been removed. Windows is back to its original state.\n\nYour settings were kept (Einstellungen.json in the program folder) – after reinstalling, everything is set up as before."
                           : "GlassDesk wurde entfernt. Windows ist wieder im Originalzustand.\n\nDeine Einstellungen bleiben erhalten (Einstellungen.json im Programmordner) – nach einer neuen Installation ist alles wieder wie vorher.", "GlassDesk");
        return 0;
    }
}
