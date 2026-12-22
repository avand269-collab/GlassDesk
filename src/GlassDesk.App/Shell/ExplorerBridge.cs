using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using GlassDesk.App.Finder;
using GlassDesk.Core;
using GlassDesk.Interop;

namespace GlassDesk.App.Shell;

/// <summary>
/// Sorgt dafür, dass es nur EINEN Dateimanager gibt: Öffnet sich ein Explorer-Fenster für einen
/// normalen Ordner (Win+E, Suche, andere Programme), übernimmt Explore 26 diesen Ort.
/// An Windows selbst wird nichts umgestellt – beim Beenden von GlassDesk ist alles wie vorher.
/// Sonderordner wie Papierkorb oder Systemsteuerung bleiben im Explorer.
/// </summary>
public sealed class ExplorerBridge
{
    private const string HomeId = "::{F874310E-B6B7-47DC-BC84-B9E6B38F5903}";
    private const string ThisPcId = "::{20D04FE0-3AEA-1069-A2D8-08002B30309D}";
    private readonly HashSet<nint> _handling = new();

    /// <summary>
    /// Fenster, die im Explorer bleiben. Sie werden nie wieder angefasst: Das erneute Anzeigen löst
    /// selbst ein "Fenster erschienen" aus und würde sonst endlos versteckt und wieder gezeigt.
    /// </summary>
    private readonly HashSet<nint> _leftInExplorer = new();
    private DateTime _specialUntil;

    /// <summary>Das nächste Explorer-Fenster ist ein Sonderordner (z. B. Papierkorb) – sofort zeigen.</summary>
    public void ExpectSpecialFolder() => _specialUntil = DateTime.Now.AddSeconds(4);

    public void OnWindowShown(nint hwnd)
    {
        if (!App.Settings.Features.FinderReplacesExplorer) return;
        _leftInExplorer.RemoveWhere(h => !Win.IsWindow(h));
        if (!ShouldTakeOver(hwnd, Native.GetClassName(hwnd), _handling, _leftInExplorer)) return;
        if (DateTime.Now < _specialUntil)
        {
            _specialUntil = default;
            _leftInExplorer.Add(hwnd);
            return;
        }
        _handling.Add(hwnd);
        Native.ShowWindow(hwnd, Win.SW_HIDE);
        int tries = 0;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
        timer.Tick += (_, _) =>
        {
            tries++;
            var (window, location) = Locate(hwnd);
            if (location is null && tries < 30) { Release(window); return; }
            timer.Stop();
            var target = TargetFor(location);
            if (target is null)
            {
                // Zuerst merken, dann zeigen – das Anzeigen meldet sich sofort wieder hier.
                _leftInExplorer.Add(hwnd);
                _handling.Remove(hwnd);
                Native.ShowWindow(hwnd, Win.SW_SHOW);
                Win.Activate(hwnd);
            }
            else
            {
                _handling.Remove(hwnd);
                try { ((dynamic)window!).Quit(); } catch (Exception ex) { Log.Warn("Explorer-Fenster nicht geschlossen", ex); }
                // Win+E meint „zum Dateimanager“: vorhandenes Fenster mit seinen Tabs statt eines leeren
                if (target == FinderWindow.Home) FinderWindow.Return(); else FinderWindow.OpenNew(target);
            }
            Release(window);
        };
        timer.Start();
    }

    /// <summary>Nur neue, noch nicht bearbeitete Explorer-Fenster werden übernommen.</summary>
    public static bool ShouldTakeOver(nint hwnd, string? className, IReadOnlySet<nint> handling, IReadOnlySet<nint> leftInExplorer) =>
        className == "CabinetWClass" && !handling.Contains(hwnd) && !leftInExplorer.Contains(hwnd);

    /// <summary>Ziel in Explore 26 – oder null, wenn der Ort im Explorer bleiben muss (z. B. Papierkorb).</summary>
    public static string? TargetFor(string? location) => location switch
    {
        HomeId => FinderWindow.Home,
        ThisPcId => FinderWindow.ThisPc,
        { } p when !p.StartsWith("::", StringComparison.Ordinal) && Directory.Exists(p) => p,
        _ => null,
    };

    private static void Release(object? o) { if (o is not null && Marshal.IsComObject(o)) Marshal.ReleaseComObject(o); }

    /// <summary>Offenes Explorer-Fenster, das gerade einen bestimmten Ort zeigt (z. B. den Papierkorb).</summary>
    public static nint? FindFolderWindow(string location)
    {
        try
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
            try
            {
                foreach (dynamic w in shell.Windows())
                {
                    try
                    {
                        string? path = w.Document?.Folder?.Self?.Path;
                        if (string.Equals(path, location, StringComparison.OrdinalIgnoreCase)) return (nint)(long)w.HWND;
                    }
                    catch (Exception) { }
                    finally { Release(w); }
                }
            }
            finally { Marshal.ReleaseComObject(shell); }
        }
        catch (Exception ex) { Log.Warn("Explorer-Fenster nicht lesbar", ex); }
        return null;
    }

    private static (object? window, string? location) Locate(nint hwnd)
    {
        try
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
            try
            {
                foreach (dynamic w in shell.Windows())
                {
                    try
                    {
                        if ((nint)(long)w.HWND != hwnd) continue;
                        string? path = w.Document?.Folder?.Self?.Path;
                        return (w, string.IsNullOrEmpty(path) ? null : path);
                    }
                    catch (Exception) { }
                }
            }
            finally { Marshal.ReleaseComObject(shell); }
        }
        catch (Exception ex) { Log.Warn("Explorer-Fenster nicht lesbar", ex); }
        return (null, null);
    }
}
