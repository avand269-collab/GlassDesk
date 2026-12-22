using System.IO;

namespace GlassDesk.App.Services;

/// <summary>Was ist gerade im Vordergrund: ein echtes Programm, der Desktop oder nur eine Windows-Fläche?</summary>
public enum ForegroundKind { App, Desktop, Transient }

public static class ForegroundRules
{
    // Startmenü, Suche, Benachrichtigungen, Schnelleinstellungen, Emoji-Tafel: liegen kurz über dem aktiven Programm
    private static readonly HashSet<string> TransientProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "StartMenuExperienceHost", "SearchHost", "SearchApp", "ShellExperienceHost", "ShellHost", "TextInputHost", "LockApp",
    };
    // Teile von explorer.exe, die kein Ordnerfenster sind: Taskleiste, Alt+Tab, Taskansicht, Infobereich
    private static readonly HashSet<string> TransientClasses = new(StringComparer.Ordinal)
    {
        "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "XamlExplorerHostIslandWindow", "MultitaskingViewFrame", "ForegroundStaging",
        "TaskSwitcherWnd", "TaskListThumbnailWnd", "NotifyIconOverflowWindow", "TopLevelWindowForOverflowXamlIsland",
    };

    public static ForegroundKind Classify(string? exePath, string? className)
    {
        if (className is "Progman" or "WorkerW") return ForegroundKind.Desktop;
        if (className is not null && TransientClasses.Contains(className)) return ForegroundKind.Transient;
        if (exePath is not null && TransientProcesses.Contains(Path.GetFileNameWithoutExtension(exePath))) return ForegroundKind.Transient;
        return ForegroundKind.App;
    }
}
