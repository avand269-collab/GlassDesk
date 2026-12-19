using System.Windows;
using GlassDesk.Core;

namespace GlassDesk.Recovery;

/// <summary>
/// GlassDesk Wiederherstellung.
///   (ohne Argumente)  Fenster mit Auswahl der Schritte
///   --all             alles ohne Fenster zurücksetzen (Exit-Code 0 = alles OK)
///   --restore-windows nur Windows auf den Zustand vor GlassDesk (Einstellungen bleiben)
///   --snapshot        nur den Windows-Originalzustand sichern (falls noch nicht vorhanden)
/// </summary>
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        AppPaths.ProcessTag = "recovery";
        base.OnStartup(e);
        var args = e.Args.Select(a => a.ToLowerInvariant()).ToArray();

        if (args.Contains("--uninstall"))
        {
            Shutdown(Uninstaller.Run());
            return;
        }

        if (args.Contains("--snapshot"))
        {
            try
            {
                WindowsStateService.CaptureIfMissing();
                Shutdown(0);
            }
            catch (Exception ex)
            {
                Log.Error("Snapshot fehlgeschlagen", ex);
                Shutdown(1);
            }
            return;
        }

        if (args.Contains("--restore-windows"))
        {
            var restored = WindowsStateService.EndSession();
            Shutdown(restored.All(r => r.Success) ? 0 : 1);
            return;
        }

        if (args.Contains("--all"))
        {
            var results = RecoveryRunner.Run(new RecoveryChoices());
            Shutdown(results.All(r => r.Success) ? 0 : 1);
            return;
        }

        new MainWindow().Show();
    }
}
