using System.Diagnostics;
using GlassDesk.Core;
using GlassDesk.Interop;

namespace GlassDesk.Recovery;

public sealed class RecoveryChoices
{
    public bool StopApp { get; set; } = true;
    public bool ShowTaskbar { get; set; } = true;
    public bool RestoreTaskbarAutoHide { get; set; } = true;
    public bool RestoreThemeSettings { get; set; } = true;
    public bool RemoveAutostart { get; set; } = true;
    public bool ResetSettings { get; set; } = true;
    public bool RestoreCursors { get; set; } = true;
    public bool RestartExplorer { get; set; }
}

/// <summary>Führt die Wiederherstellung aus. Bewusst ohne Abhängigkeit vom Design-System,
/// damit sie auch funktioniert, wenn GlassDesk selbst defekt ist.</summary>
public static class RecoveryRunner
{
    public static List<StepResult> Run(RecoveryChoices c, Action<StepResult>? onStep = null)
    {
        var results = new List<StepResult>();
        void Add(StepResult r) { results.Add(r); onStep?.Invoke(r); }

        if (c.StopApp) Add(Safe("GlassDesk beenden", StopGlassDesk));

        var restored = WindowsStateService.Restore(new RestoreOptions
        {
            ShowTaskbar = c.ShowTaskbar,
            RestoreTaskbarAutoHide = c.RestoreTaskbarAutoHide,
            RestoreThemeSettings = c.RestoreThemeSettings,
            RemoveAutostart = c.RemoveAutostart,
            ResetSettings = c.ResetSettings,
            RestoreCursors = c.RestoreCursors,
        });
        foreach (var r in restored) Add(r);

        if (c.RestartExplorer) Add(Safe("Windows-Explorer neu starten", RestartExplorer));
        return results;
    }

    private static StepResult StopGlassDesk()
    {
        const string name = "GlassDesk beenden";
        var running = Process.GetProcessesByName(AppPaths.MainProcessName);
        if (running.Length == 0) return new(name, true, "GlassDesk lief nicht.");

        // Zuerst höflich bitten (GlassDesk räumt dann selbst auf) …
        if (EventWaitHandle.TryOpenExisting(AppPaths.ShutdownEventName, out var ev))
        {
            using (ev) ev.Set();
        }

        bool forced = false;
        foreach (var p in running)
        {
            using (p)
            {
                if (p.WaitForExit(4000)) continue;
                // … und erst danach erzwingen.
                try { p.Kill(); p.WaitForExit(3000); forced = true; }
                catch (Exception ex) { Log.Warn("Prozess konnte nicht beendet werden", ex); }
            }
        }

        int still = Process.GetProcessesByName(AppPaths.MainProcessName).Length;
        if (still > 0) return new(name, false, $"{still} Prozess(e) laufen noch.");
        return new(name, true, forced ? "Beendet (erzwungen)." : "Sauber beendet.");
    }

    private static StepResult RestartExplorer()
    {
        const string name = "Windows-Explorer neu starten";
        foreach (var p in Process.GetProcessesByName("explorer"))
        {
            using (p)
            {
                try { p.Kill(); p.WaitForExit(5000); }
                catch (Exception ex) { Log.Warn("Explorer konnte nicht beendet werden", ex); }
            }
        }

        // Windows startet den Explorer normalerweise selbst neu – sonst starten wir ihn.
        for (int i = 0; i < 10 && Native.FindWindow("Shell_TrayWnd", null) == 0; i++) Thread.Sleep(500);
        if (Native.FindWindow("Shell_TrayWnd", null) == 0)
        {
            Process.Start(new ProcessStartInfo("explorer.exe") { UseShellExecute = true });
            for (int i = 0; i < 20 && Native.FindWindow("Shell_TrayWnd", null) == 0; i++) Thread.Sleep(500);
        }

        bool ok = Native.FindWindow("Shell_TrayWnd", null) != 0;
        return new(name, ok, ok ? "Explorer läuft wieder." : "Explorer startet nicht – bitte Strg+Shift+Esc → Datei → Neuen Task: explorer.exe");
    }

    private static StepResult Safe(string name, Func<StepResult> step)
    {
        try { return step(); }
        catch (Exception ex)
        {
            Log.Error($"Schritt '{name}' fehlgeschlagen", ex);
            return new(name, false, ex.Message);
        }
    }
}
