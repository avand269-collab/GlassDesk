using System.Diagnostics;
using GlassDesk.Core;

namespace GlassDesk.Recovery;

/// <summary>
/// Einstieg. Der Wächter läuft hier ganz ohne Oberfläche, damit er kaum Speicher braucht:
///   --watch PID       startet den eigentlichen Wächter losgelöst und endet sofort
///   --watch-now PID   wartet auf das Ende von GlassDesk und räumt auf, wenn es dazu selbst nicht mehr kam
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args is ["--watch", var id] && int.TryParse(id, out _))
        {
            // Zwischenschritt: „Prozessstruktur beenden“ im Task-Manager träfe sonst auch den Wächter
            using var p = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, ["--watch-now", id]) { UseShellExecute = false, CreateNoWindow = true });
            return p is null ? 1 : 0;
        }
        if (args is ["--watch-now", var target] && int.TryParse(target, out int pid)) return Watch(pid);

        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }

    private static int Watch(int pid)
    {
        AppPaths.ProcessTag = "wächter";
        try
        {
            using var app = Process.GetProcessById(pid);
            if (app.ProcessName.Equals(AppPaths.MainProcessName, StringComparison.OrdinalIgnoreCase)) app.WaitForExit();
        }
        catch (ArgumentException) { } // schon beendet: gleich prüfen, ob aufgeräumt wurde

        // Sauber beendet: GlassDesk hat Windows selbst zurückgestellt
        if (WindowsStateService.Load() is not { SessionActive: true }) return 0;
        // Läuft schon wieder ein GlassDesk, übernimmt es den gesicherten Originalzustand und hat einen eigenen Wächter
        var running = Process.GetProcessesByName(AppPaths.MainProcessName);
        foreach (var p in running) p.Dispose();
        if (running.Length > 0) return 0;

        Log.Warn("GlassDesk wurde unerwartet beendet – Windows wird zurückgestellt.");
        return WindowsStateService.EndSession().All(r => r.Success) ? 0 : 1;
    }
}
