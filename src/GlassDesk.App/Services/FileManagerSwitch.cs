using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using GlassDesk.App.Finder;
using GlassDesk.App.Shell;
using GlassDesk.Core;

namespace GlassDesk.App.Services;

/// <summary>
/// Umschalten zwischen Explore 26 und dem normalen Windows Explorer – in beide Richtungen, am selben Ort.
/// Gespeichert wird nur die GlassDesk-Einstellung; an Windows selbst wird nichts umgestellt.
/// </summary>
public static class FileManagerSwitch
{
    public static bool UsesExplore26 => App.Settings.Features.FinderReplacesExplorer;

    /// <summary>Dieses Explore-26-Fenster wird zum Windows Explorer (gleicher Ordner). Ab jetzt öffnet GlassDesk Ordner im Explorer.</summary>
    public static void ToWindowsExplorer(FinderWindow? from)
    {
        Set(false);
        var path = from?.CurrentPath ?? FinderWindow.Home;
        OpenInExplorer(path);
        from?.Close();
        Log.Info("Dateimanager: Windows Explorer");
        NotificationStore.Add("Windows Explorer aktiv", "Zurück zu Explore 26: Menüleiste → Explorer → „Zu Explore 26 wechseln“ oder Rechtsklick auf das Dock-Symbol.");
    }

    /// <summary>Zurück zu Explore 26: offene Explorer-Fenster werden am selben Ort in Explore 26 geöffnet.</summary>
    public static void ToExplore26() => ToExplore26(openIfNone: true);

    public static void ToExplore26(bool openIfNone)
    {
        Set(true);
        int moved = 0;
        var targets = new List<string>();
        try
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
            try
            {
                var windows = new List<dynamic>();
                foreach (dynamic w in shell.Windows()) windows.Add(w);
                foreach (dynamic w in windows)
                {
                    try
                    {
                        string? path = w.Document?.Folder?.Self?.Path;
                        if (ExplorerBridge.TargetFor(path) is not { } target) continue; // z. B. Papierkorb bleibt im Explorer
                        w.Quit();
                        targets.Add(target);
                        moved++;
                    }
                    catch (Exception) { }
                    finally { if (Marshal.IsComObject(w)) Marshal.ReleaseComObject(w); }
                }
            }
            finally { Marshal.ReleaseComObject(shell); }
        }
        catch (Exception ex) { Log.Warn("Explorer-Fenster nicht lesbar", ex); }
        // Erst die gemerkten Tabs, dann nur noch Ordner, die dort nicht schon offen sind
        if (FinderWindow.All.Count > 0 || App.Settings.Finder.Session.Count > 0 ? moved > 0 || openIfNone : moved == 0 && openIfNone) FinderWindow.Return();
        foreach (var t in targets.Where(t => !FinderWindow.All.Any(w => w.TabLocations.Contains(t, StringComparer.OrdinalIgnoreCase)))) FinderWindow.OpenNew(t);
        Log.Info($"Dateimanager: Explore 26 ({moved} Fenster übernommen)");
    }

    /// <summary>Ordner (auch Explore-26-Orte wie „Home“) im Windows Explorer öffnen.</summary>
    public static void OpenInExplorer(string path, string? select = null)
    {
        string arg = select is not null ? $"/select,\"{select}\"" : path switch
        {
            FinderWindow.ThisPc => "shell:MyComputerFolder",
            FinderWindow.Network => "shell:NetworkPlacesFolder",
            FinderWindow.Apps => "shell:AppsFolder",
            { } p when p.StartsWith("::", StringComparison.Ordinal) || !Directory.Exists(p) => "shell:::{F874310E-B6B7-47DC-BC84-B9E6B38F5903}",
            { } p => $"\"{p}\"",
        };
        try { Process.Start(new ProcessStartInfo("explorer.exe", arg) { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) { Log.Warn("Explorer konnte nicht geöffnet werden", ex); }
    }

    private static void Set(bool explore26)
    {
        App.Settings.Features.FinderReplacesExplorer = explore26;
        App.SaveSettings();
        Changed?.Invoke();
    }

    public static event Action? Changed;
}
