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
                Finder.FinderWindow.OpenNew();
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
            MessageBox.Show($"„{Path.GetFileName(target)}“ konnte nicht geöffnet werden.\n\n{ex.Message}", "GlassDesk", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
    }

    /// <summary>Ordner öffnen sich in Explore 26, alles andere mit dem zugehörigen Programm.</summary>
    public static void OpenFile(string path)
    {
        if (Directory.Exists(path)) { Finder.FinderWindow.OpenNew(path); return; }
        if (path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) && AppCatalog.ResolveShortcut(path) is { } t && Directory.Exists(t))
        {
            Finder.FinderWindow.OpenNew(t);
            return;
        }
        Launch(path);
    }

    public static void RevealInFinder(string path) => Finder.FinderWindow.Reveal(path);

    public static void RevealInExplorer(string path) => RevealInFinder(path);

    public static void ShowProperties(string path)
    {
        var owner = Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive);
        nint hwnd = owner is null ? 0 : new System.Windows.Interop.WindowInteropHelper(owner).Handle;
        if (!ShellNative.ShowProperties(hwnd, path)) Log.Warn($"Eigenschaften nicht verfügbar: {path}");
    }

    /// <summary>Der Papierkorb bleibt im Explorer. GlassDesk weiß vorher Bescheid und versteckt das Fenster nicht erst kurz.</summary>
    public static void OpenRecycleBin()
    {
        Shell.ShellHost.Current?.Explorer.ExpectSpecialFolder();
        Launch("explorer.exe", "shell:RecycleBinFolder");
    }

    /// <summary>Win-Taste drücken (öffnet das Windows-Startmenü).</summary>
    public static void OpenStartMenu() => Win.SendKeys(VK_LWIN);

    public static void Sleep()
    {
        if (!System.Windows.Forms.Application.SetSuspendState(System.Windows.Forms.PowerState.Suspend, false, false))
            MessageBox.Show("Windows hat den Ruhezustand abgelehnt.", "GlassDesk", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    public static void Lock() => Win.LockWorkStation();

    /// <summary>Neustart/Ausschalten/Abmelden – immer erst nachfragen.</summary>
    public static void Power(string kind)
    {
        var (question, args) = kind switch
        {
            "restart" => ("Möchtest du den Computer jetzt neu starten?\nNicht gespeicherte Arbeit in offenen Programmen kann verloren gehen.", "/r /t 0"),
            "shutdown" => ("Möchtest du den Computer jetzt ausschalten?\nNicht gespeicherte Arbeit in offenen Programmen kann verloren gehen.", "/s /t 0"),
            "logoff" => ("Möchtest du dich jetzt abmelden?\nNicht gespeicherte Arbeit in offenen Programmen kann verloren gehen.", "/l"),
            _ => (null, null),
        };
        if (question is null) return;
        if (MessageBox.Show(question, "GlassDesk", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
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
            return path;
        }
        catch (Exception ex)
        {
            Log.Error("Ordner konnte nicht erstellt werden", ex);
            MessageBox.Show($"Der Ordner konnte nicht erstellt werden.\n\n{ex.Message}", "GlassDesk", MessageBoxButton.OK, MessageBoxImage.Warning);
            return null;
        }
    }
}
