using GlassDesk.Core;
using GlassDesk.Interop;

namespace GlassDesk.App.Services;

/// <summary>
/// Blendet die Windows-Taskleiste aus, solange GlassDesk läuft, und stellt sie beim
/// Beenden (auch nach Absturz oder Not-Aus) aus dem gesicherten Originalzustand wieder her.
/// </summary>
public sealed class TaskbarController : IDisposable
{
    public bool IsHiding { get; private set; }
    private bool _temporarilyShown;

    /// <summary>Während Startmenü/Windows-Suche offen sind, ist die echte Taskleiste sichtbar.</summary>
    public void ShowTemporarily(bool show)
    {
        if (!IsHiding || _temporarilyShown == show) return;
        _temporarilyShown = show;
        Taskbar.SetVisible(show);
    }

    public void Hide()
    {
        try
        {
            // Auto-Ausblenden sorgt dafür, dass Windows keinen Platz mehr für die Leiste reserviert.
            if (!Taskbar.GetAutoHide()) Taskbar.SetAutoHide(true);
            Taskbar.SetVisible(false);
            IsHiding = true;
            Log.Info("Windows-Taskleiste ausgeblendet.");
        }
        catch (Exception ex)
        {
            Log.Error("Taskleiste konnte nicht ausgeblendet werden", ex);
        }
    }

    /// <summary>Wenn Windows die Leiste von selbst wieder zeigt (z. B. Startmenü), erneut ausblenden.</summary>
    public void OnWindowShown(nint hwnd)
    {
        if (!IsHiding || _temporarilyShown) return;
        var cls = Native.GetClassName(hwnd);
        if (cls is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
            Native.ShowWindow(hwnd, 0);
    }

    /// <summary>
    /// Windows zeigt eine automatisch ausgeblendete Taskleiste, sobald die Maus ganz unten ankommt.
    /// Das wird regelmäßig zurückgenommen – außer beim Startmenü (Win-Taste).
    /// </summary>
    public void Enforce()
    {
        if (!IsHiding || _temporarilyShown) return;
        foreach (var bar in Taskbar.FindTaskbars())
            if (IsWindowVisible(bar)) Native.ShowWindow(bar, 0);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);

    public void Restore()
    {
        if (!IsHiding) return;
        IsHiding = false;
        try
        {
            Taskbar.SetVisible(true);
            var original = WindowsStateService.Load()?.TaskbarAutoHide ?? false;
            if (Taskbar.GetAutoHide() != original) Taskbar.SetAutoHide(original);
            Log.Info("Windows-Taskleiste wiederhergestellt.");
        }
        catch (Exception ex)
        {
            Log.Error("Taskleiste konnte nicht wiederhergestellt werden", ex);
        }
    }

    public void Dispose() => Restore();
}
