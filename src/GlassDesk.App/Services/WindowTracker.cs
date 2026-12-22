using System.Diagnostics;
using System.Windows.Threading;
using GlassDesk.Interop;

namespace GlassDesk.App.Services;

public sealed record TrackedWindow(nint Hwnd, string Title, string? ExePath, bool IsMinimized, string? AppId = null);

/// <summary>
/// Kennt alle offenen Programmfenster und das aktive Programm.
/// Reagiert auf Systemereignisse statt ständig abzufragen.
/// </summary>
public sealed class WindowTracker : IDisposable
{
    private readonly WinEvents _events;
    private readonly DispatcherTimer _debounce;
    private readonly Dictionary<uint, string?> _pathCache = new();
    private readonly uint _ownPid = (uint)Environment.ProcessId;

    public IReadOnlyList<TrackedWindow> Windows { get; private set; } = [];

    /// <summary>Letztes Fenster eines anderen Programms, das im Vordergrund war.</summary>
    public nint LastExternalForeground { get; private set; }
    public string? LastExternalExe { get; private set; }

    public event Action? WindowsChanged;
    /// <summary>Feuert bei jedem Vordergrundwechsel (auch auf eigene Fenster).</summary>
    public event Action<nint, bool>? ForegroundChanged; // hwnd, isOwnProcess
    /// <summary>Für die Taskleisten-Steuerung: ein Fenster wurde eingeblendet.</summary>
    public event Action<nint>? WindowShown;
    /// <summary>Windows hat ein Fenster ein- oder ausgeblendet, ohne es zu schließen (Startmenü, Suche).</summary>
    public event Action<nint>? WindowCloakChanged;
    /// <summary>Ein Fenster wurde fertig verschoben oder in der Größe geändert.</summary>
    public event Action<nint>? WindowMoved;

    public WindowTracker()
    {
        _debounce = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(120) };
        _debounce.Tick += (_, _) => { _debounce.Stop(); Refresh(); };
        _events = new WinEvents(OnEvent, skipOwnProcess: true);
        Refresh();
        var fg = Win.GetForegroundWindow();
        if (fg != 0 && Win.GetProcessId(fg) != _ownPid) SetExternalForeground(fg);
    }

    private void OnEvent(uint type, nint hwnd, int idObject, int idChild)
    {
        if (idObject != 0 || hwnd == 0) return; // nur ganze Fenster (OBJID_WINDOW)

        if (type == WinEvents.EVENT_SYSTEM_FOREGROUND)
        {
            bool own = Win.GetProcessId(hwnd) == _ownPid;
            if (!own) SetExternalForeground(hwnd);
            ForegroundChanged?.Invoke(hwnd, own);
        }
        if (type == WinEvents.EVENT_OBJECT_SHOW) WindowShown?.Invoke(hwnd);
        if (type is WinEvents.EVENT_OBJECT_CLOAKED or WinEvents.EVENT_OBJECT_UNCLOAKED) WindowCloakChanged?.Invoke(hwnd);
        if (type == WinEvents.EVENT_SYSTEM_MOVESIZEEND) { WindowMoved?.Invoke(hwnd); return; }

        _debounce.Stop();
        _debounce.Start();
    }

    /// <summary>Startmenü, Suche, Alt+Tab usw. sind kein aktives Programm – das bisherige bleibt gemerkt.</summary>
    public ForegroundKind KindOf(nint hwnd) => ForegroundRules.Classify(PathFor(Win.GetProcessId(hwnd)), Native.GetClassName(hwnd));

    private void SetExternalForeground(nint hwnd)
    {
        if (KindOf(hwnd) != ForegroundKind.App) return;
        LastExternalForeground = hwnd;
        LastExternalExe = PathFor(Win.GetProcessId(hwnd));
    }

    public string? PathFor(uint pid)
    {
        if (!_pathCache.TryGetValue(pid, out var path))
        {
            path = Win.GetProcessPath(pid);
            _pathCache[pid] = path;
        }
        return path;
    }

    public void Refresh()
    {
        var list = new List<TrackedWindow>();
        var seenPids = new HashSet<uint>();
        foreach (var h in Win.EnumAppWindows())
        {
            uint pid = Win.GetProcessId(h);
            if (pid == _ownPid) continue;
            seenPids.Add(pid);
            var exe = PathFor(pid);
            // Store-Apps laufen alle im selben Rahmenprogramm – dort zählt die App-Kennung
            string? appId = exe is not null && exe.EndsWith("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase) ? ShellNative.GetAppId(h) : null;
            list.Add(new TrackedWindow(h, Win.GetTitle(h), exe, Win.IsIconic(h), appId));
        }
        foreach (var dead in _pathCache.Keys.Where(p => !seenPids.Contains(p)).ToList()) _pathCache.Remove(dead);

        if (!SameAs(list))
        {
            Windows = list;
            WindowsChanged?.Invoke();
        }
    }

    private bool SameAs(List<TrackedWindow> list) =>
        list.Count == Windows.Count && list.Zip(Windows).All(p => p.First == p.Second);

    public IEnumerable<TrackedWindow> WindowsOf(string? exePath) =>
        exePath is null ? [] : Windows.Where(w => string.Equals(w.ExePath, exePath, StringComparison.OrdinalIgnoreCase));

    public IEnumerable<TrackedWindow> WindowsOf(DockApp app) => app.AppId is { } id
        ? Windows.Where(w => string.Equals(w.AppId, id, StringComparison.OrdinalIgnoreCase))
        : WindowsOf(app.ExePath);

    public void Dispose()
    {
        _debounce.Stop();
        _events.Dispose();
    }
}
