using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using GlassDesk.App.Shell;
using GlassDesk.Core;

namespace GlassDesk.App.Services;

/// <summary>
/// Speicher-Verwaltung: gibt frei, was gerade niemand braucht, und passt sich an den PC an.
///   Leistung   – hält mehr im Zwischenspeicher, gibt erst bei echter Knappheit frei
///   Ausgewogen – Standard ab 32 GB RAM
///   Sparsam    – Standard bis 16 GB RAM: kleinere Zwischenspeicher, räumt in Pausen auf,
///                Schreibtisch-Widgets ruhen, solange ein maximiertes Fenster sie verdeckt
/// Effekte (Glas, Animationen) bleiben in jedem Modus an.
/// </summary>
public static class MemoryService
{
    private static DispatcherTimer? _timer, _watch;
    private static DateTime _lastPressureRelease, _lastIdleRelease;

    public static readonly string[] Modes = ["Auto", "Leistung", "Ausgewogen", "Sparsam"];

    /// <summary>Gesamter Arbeitsspeicher des PCs in GB.</summary>
    public static double TotalRamGb => Status() is { } s ? s.ullTotalPhys / 1073741824.0 : 16;

    /// <summary>Der tatsächlich aktive Modus ("Auto" wird nach RAM-Größe aufgelöst).</summary>
    public static string EffectiveMode => App.Settings.Features.MemoryMode switch
    {
        "Leistung" or "Ausgewogen" or "Sparsam" => App.Settings.Features.MemoryMode,
        _ => TotalRamGb <= 17 ? "Sparsam" : "Ausgewogen",
    };

    public static bool Saving => EffectiveMode == "Sparsam";

    private static int FileIconLimit => EffectiveMode switch { "Leistung" => 4000, "Sparsam" => 250, _ => 1200 };
    private static int PressureLoad => EffectiveMode switch { "Leistung" => 92, "Sparsam" => 78, _ => 86 };

    /// <summary>Startet die regelmäßige, sehr leichte Prüfung (alle 20 Sekunden).</summary>
    public static void Start()
    {
        if (_watch is not null) return;
        _watch = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(20) };
        _watch.Tick += (_, _) => Check();
        _watch.Start();
        Log.Info($"Speicher-Modus: {EffectiveMode} ({TotalRamGb:0} GB RAM)");
    }

    public static void Stop() { _watch?.Stop(); _watch = null; }

    private static void Check()
    {
        try
        {
            if (IconService.FileIconCount > FileIconLimit) IconService.TrimFileIcons();

            // Windows wird der Speicher knapp → sofort zurückgeben, was entbehrlich ist
            if (Status() is { } s && s.dwMemoryLoad >= PressureLoad && DateTime.Now - _lastPressureRelease > TimeSpan.FromMinutes(1))
            {
                _lastPressureRelease = DateTime.Now;
                Log.Info($"Speicher knapp ({s.dwMemoryLoad} % belegt) – GlassDesk gibt frei.");
                ReleaseNow();
                return;
            }

            // Sparsam: in Pausen (keine Eingabe seit 90 s) einmal aufräumen
            if (Saving && IdleTime() > TimeSpan.FromSeconds(90) && DateTime.Now - _lastIdleRelease > TimeSpan.FromMinutes(5))
            {
                _lastIdleRelease = DateTime.Now;
                ReleaseNow();
            }
        }
        catch (Exception ex) { Log.Warn("Speicherprüfung", ex); }
    }

    /// <summary>Kurz nach dem Schließen eines Fensters aufräumen, damit ein schnelles Wiederöffnen flüssig bleibt.</summary>
    public static void Schedule()
    {
        if (!App.Settings.Features.ReleaseIdleMemory) return;
        if (_timer is null)
        {
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(Saving ? 6 : 12) };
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

    /// <summary>
    /// (im RAM wie im Task-Manager, zugesagte Reserve). Die Reserve ist Speicher, den Windows GlassDesk
    /// verspricht – belegt wird er erst, wenn er wirklich gebraucht wird.
    /// </summary>
    public static (double InRamMb, double CommittedMb) Usage()
    {
        using var p = Process.GetCurrentProcess();
        double inRam = p.WorkingSet64 / 1048576.0;
        var c = new PROCESS_MEMORY_COUNTERS_EX2 { cb = (uint)Marshal.SizeOf<PROCESS_MEMORY_COUNTERS_EX2>() };
        if (GetProcessMemoryInfo(p.Handle, ref c, c.cb) && c.PrivateWorkingSetSize > 0) inRam = c.PrivateWorkingSetSize / 1048576.0;
        return (inRam, p.PrivateMemorySize64 / 1048576.0);
    }

    private static TimeSpan IdleTime()
    {
        var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        return GetLastInputInfo(ref info) ? TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - info.dwTime)) : TimeSpan.Zero;
    }

    private static MEMORYSTATUSEX? Status()
    {
        var s = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        return GlobalMemoryStatusEx(ref s) ? s : null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX { public uint dwLength, dwMemoryLoad; public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual; }

    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO { public uint cbSize, dwTime; }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_MEMORY_COUNTERS_EX2
    {
        public uint cb, PageFaultCount;
        public nuint PeakWorkingSetSize, WorkingSetSize, QuotaPeakPagedPoolUsage, QuotaPagedPoolUsage, QuotaPeakNonPagedPoolUsage, QuotaNonPagedPoolUsage, PagefileUsage, PeakPagefileUsage, PrivateUsage, PrivateWorkingSetSize;
        public ulong SharedCommitUsage;
    }

    [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX status);
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LASTINPUTINFO info);
    [DllImport("psapi.dll")] private static extern bool GetProcessMemoryInfo(nint process, ref PROCESS_MEMORY_COUNTERS_EX2 counters, uint size);
}
