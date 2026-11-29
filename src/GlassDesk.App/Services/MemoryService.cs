using System.Diagnostics;
using System.Windows.Threading;
using GlassDesk.App.Shell;

namespace GlassDesk.App.Services;

/// <summary>Gibt Daten frei, die gerade niemand braucht: Dateisymbole, die Programmliste und ungenutzten Speicher.</summary>
public static class MemoryService
{
    private static DispatcherTimer? _timer;

    /// <summary>Kurz nach dem Schließen eines Fensters aufräumen, damit ein schnelles Wiederöffnen flüssig bleibt.</summary>
    public static void Schedule()
    {
        if (!App.Settings.Features.ReleaseIdleMemory) return;
        if (_timer is null)
        {
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(12) };
            _timer.Tick += (_, _) => { _timer.Stop(); ReleaseNow(); };
        }
        _timer.Stop();
        _timer.Start();
    }

    public static void ReleaseNow()
    {
        if (Finder.FinderWindow.All.Count == 0) IconService.TrimFileIcons();
        if (!SpotlightWindow.IsOpen) SearchService.ReleaseCaches();
        App.TrimMemory();
    }

    public static (double WorkingMb, double PrivateMb) Usage()
    {
        using var p = Process.GetCurrentProcess();
        return (p.WorkingSet64 / 1048576.0, p.PrivateMemorySize64 / 1048576.0);
    }
}
