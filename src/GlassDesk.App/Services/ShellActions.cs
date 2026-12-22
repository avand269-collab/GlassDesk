using System.Diagnostics;
using System.IO;
using System.Windows;
using GlassDesk.Core;
using GlassDesk.Interop;

namespace GlassDesk.App.Services;

/// <summary>Echte Aktionen: Programme starten, Dateien öffnen, Energieoptionen.</summary>
public static class ShellActions
{
    public static bool Launch(string target, string? args = null)
    {
        try
        {
            if (target.Equals(AppCatalog.Finder, StringComparison.OrdinalIgnoreCase))
            {
                if (!FileManagerSwitch.UsesExplore26) { FileManagerSwitch.OpenInExplorer(Finder.FinderWindow.Home); return true; }
                Finder.FinderWindow.Return();
                return true;
            }
            if (target.Equals(AppCatalog.Settings, StringComparison.OrdinalIgnoreCase))
            {
                ((App)Application.Current).OpenSettings();
                return true;
            }
            if (args is null && App.Settings.Features.FinderReplacesExplorer && Directory.Exists(target))
            {
                Finder.FinderWindow.OpenNew(target);
                return true;
            }
            if (target.Equals(AppCatalog.Calendar, StringComparison.OrdinalIgnoreCase))
            {
                Windows.CalendarWindow.Open(null);
                return true;
            }
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true, Arguments = args ?? string.Empty })?.Dispose();
            return true;
        }
        catch (Exception ex)
        {
            Log.Error($"Start fehlgeschlagen: {target}", ex);
            Windows.MacAlert.Show(null, $"„{Path.GetFileName(target)}“ konnte nicht geöffnet werden", ex.Message, Windows.AlertKind.Warning);
            return false;
        }
    }

    /// <summary>Ordner öffnen sich in Explore 26, alles andere mit dem zugehörigen Programm.</summary>
    public static void OpenFile(string path)
    {
        if (Directory.Exists(path)) { OpenFolder(path); return; }
        if (path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) && AppCatalog.ResolveShortcut(path) is { } t && Directory.Exists(t))
        {
            OpenFolder(t);
            return;
        }
        Launch(path);
    }

    private static readonly string[] ProgramExtensions = [".exe", ".com", ".bat", ".cmd"];

    /// <summary>Ein Programm oder eine Verknüpfung darauf – solche Symbole öffnen Dateien, die man auf sie zieht.</summary>
    public static bool IsProgram(string? path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;
        if (path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) path = AppCatalog.ResolveShortcut(path);
        return path is not null && ProgramExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase) && File.Exists(path);
    }

    /// <summary>Dateien mit diesem Programm öffnen, wie beim Ablegen auf ein Symbol in Windows. Die Dateien bleiben, wo sie sind.</summary>
    public static bool OpenFilesWith(string program, IReadOnlyList<string> files)
    {
        // Immer in Anführungszeichen: Zeichen wie & im Dateinamen dürfen nie als Befehl gelten
        var info = new ProcessStartInfo(program) { UseShellExecute = true, Arguments = string.Join(" ", files.Select(f => $"\"{f.TrimEnd('\\')}\"")) };
        if (!program.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) info.WorkingDirectory = Path.GetDirectoryName(program) ?? "";
        try
        {
            Process.Start(info)?.Dispose();
            Log.Info($"Geöffnet mit {Path.GetFileName(program)}: {files.Count} Datei(en)");
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn($"Öffnen mit {program}", ex);
            if (ex is System.ComponentModel.Win32Exception { NativeErrorCode: 1223 }) return false; // selbst abgebrochen
            Windows.MacAlert.Show(null, Loc.T("Datei konnte nicht geöffnet werden"), ex.Message);
            return false;
        }
    }

    public static void RevealInFinder(string path)
    {
        if (FileManagerSwitch.UsesExplore26) Finder.FinderWindow.Reveal(path);
        else FileManagerSwitch.OpenInExplorer(path, select: path);
    }

    /// <summary>Ordner im gewählten Dateimanager öffnen (Explore 26 oder Windows Explorer).</summary>
    public static void OpenFolder(string path)
    {
        if (FileManagerSwitch.UsesExplore26) Finder.FinderWindow.OpenNew(path);
        else FileManagerSwitch.OpenInExplorer(path);
    }

    public static void RevealInExplorer(string path) => RevealInFinder(path);

    /// <summary>„Informationen“ im Mac-Stil; virtuelle Orte und Fehler fallen auf den Windows-Dialog zurück.</summary>
    public static void ShowProperties(string path)
    {
        if (File.Exists(path) || Directory.Exists(path))
        {
            try { Windows.InfoWindow.ShowFor(path); return; }
            catch (Exception ex) { Log.Warn($"Informationen: {path}", ex); }
        }
        ShowWindowsProperties(path);
    }

    /// <summary>Der echte Eigenschaften-Dialog von Windows (Sicherheit, Freigabe, Details …).</summary>
    public static void ShowWindowsProperties(string path)
    {
        var owner = Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive);
        nint hwnd = owner is null ? 0 : new System.Windows.Interop.WindowInteropHelper(owner).Handle;
        if (!ShellNative.ShowProperties(hwnd, path)) Log.Warn($"Eigenschaften nicht verfügbar: {path}");
    }

    /// <summary>Der Papierkorb bleibt im Explorer. GlassDesk weiß vorher Bescheid und versteckt das Fenster nicht erst kurz.</summary>
    public static void OpenRecycleBin()
    {
        // Schon offen (auch minimiert oder hinter anderen Fenstern)? Dann dieses Fenster nach vorne holen.
        if (Shell.ExplorerBridge.FindFolderWindow(RecycleBinId) is { } open) { BringToFront(open); return; }
        Shell.ShellHost.Current?.Explorer.ExpectSpecialFolder();
        AllowSetForegroundWindow(-1); // Explorer darf sein Fenster nach vorne bringen
        Launch("explorer.exe", "shell:RecycleBinFolder");
        // Sicherheitsnetz: Fenster suchen, bis es da ist, und sichtbar nach vorne holen
        int tries = 0;
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        timer.Tick += (_, _) =>
        {
            if (Shell.ExplorerBridge.FindFolderWindow(RecycleBinId) is { } hwnd) { timer.Stop(); BringToFront(hwnd); return; }
            if (++tries >= 32) { timer.Stop(); Log.Warn("Papierkorb-Fenster ist nicht erschienen."); }
        };
        timer.Start();
    }

    private const string RecycleBinId = "::{645FF040-5081-101B-9F08-00AA002F954E}";
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(int processId);

    private static void BringToFront(nint hwnd)
    {
        if (Win.IsIconic(hwnd)) Native.ShowWindow(hwnd, 9 /* SW_RESTORE */);
        else Native.ShowWindow(hwnd, Win.SW_SHOW);
        Win.Activate(hwnd);
    }

    /// <summary>Win-Taste drücken (öffnet das Windows-Startmenü).</summary>
    public static void OpenStartMenu() => Win.SendKeys(VK_LWIN);

    public static void Sleep()
    {
        if (!System.Windows.Forms.Application.SetSuspendState(System.Windows.Forms.PowerState.Suspend, false, false))
            Windows.MacAlert.Show(null, "Ruhezustand nicht möglich", "Windows hat den Ruhezustand abgelehnt.");
    }

    public static void Lock() => Win.LockWorkStation();

    /// <summary>Neustart/Ausschalten/Abmelden – immer erst nachfragen.</summary>
    public static void Power(string kind)
    {
        var (question, button, args) = kind switch
        {
            "restart" => ("Möchtest du den Computer jetzt neu starten?", "Neustart", "/r /t 0"),
            "shutdown" => ("Möchtest du den Computer jetzt ausschalten?", "Ausschalten", "/s /t 0"),
            "logoff" => ("Möchtest du dich jetzt abmelden?", "Abmelden", "/l"),
            _ => (null, null, null),
        };
        if (question is null) return;
        if (!Windows.MacAlert.Ask(null, question, "Nicht gespeicherte Arbeit in offenen Programmen kann verloren gehen.", button!, kind: Windows.AlertKind.Question)) return;
        Log.Info($"Energieaktion: {kind}");
        ((App)Application.Current).PrepareForSystemExit();
        Process.Start(new ProcessStartInfo("shutdown.exe", args!) { CreateNoWindow = true, UseShellExecute = false })?.Dispose();
    }

    /// <summary>Schickt eine Tastenkombination an das zuletzt aktive Programm.</summary>
    public static void SendToApp(nint hwnd, params byte[] keys)
    {
        if (hwnd == 0 || !Win.IsWindow(hwnd)) return;
        Win.Activate(hwnd);
        Application.Current.Dispatcher.BeginInvoke(() => Win.SendKeys(keys), System.Windows.Threading.DispatcherPriority.Background);
    }

    public const byte VK_CONTROL = 0x11, VK_SHIFT = 0x10, VK_MENU = 0x12, VK_LWIN = 0x5B, VK_F11 = 0x7A;

    /// <summary>Legt einen neuen Ordner an ("Neuer Ordner", "Neuer Ordner 2", …) und gibt den Pfad zurück.</summary>
    public static string? CreateFolder(string parent)
    {
        try
        {
            var path = Path.Combine(parent, "Neuer Ordner");
            for (int i = 2; Directory.Exists(path) || File.Exists(path); i++) path = Path.Combine(parent, $"Neuer Ordner {i}");
            Directory.CreateDirectory(path);
            Finder.FileUndo.Created("Neuer Ordner", [path]);
            return path;
        }
        catch (Exception ex)
        {
            Log.Error("Ordner konnte nicht erstellt werden", ex);
            Windows.MacAlert.Show(null, "Ordner nicht erstellt", ex.Message, Windows.AlertKind.Warning);
            return null;
        }
    }
}
