using System.Text.Json;
using GlassDesk.Interop;

namespace GlassDesk.Core;

/// <summary>Originalzustand von Windows, bevor GlassDesk zum ersten Mal etwas verändert hat.</summary>
public sealed record WindowsStateSnapshot
{
    public DateTime CapturedAt { get; init; }
    public int? EnableTransparency { get; init; }
    public int? AppsUseLightTheme { get; init; }
    public int? SystemUsesLightTheme { get; init; }
    public bool? TaskbarAutoHide { get; init; }
    /// <summary>Mauszeiger-Schema vor der ersten Änderung durch GlassDesk.</summary>
    public Dictionary<string, string>? Cursors { get; init; }
    /// <summary>true = GlassDesk läuft bzw. wurde nicht sauber beendet. null = ältere Datei (wie true behandeln).</summary>
    public bool? SessionActive { get; init; }
}

public sealed record StepResult(string Name, bool Success, string Message);

public sealed class RestoreOptions
{
    public bool ShowTaskbar { get; set; } = true;
    public bool RestoreTaskbarAutoHide { get; set; } = true;
    public bool RestoreThemeSettings { get; set; } = true;
    public bool RemoveAutostart { get; set; } = true;
    public bool ResetSettings { get; set; } = true;
    public bool RestoreCursors { get; set; } = true;
}

public static class WindowsStateService
{
    public static WindowsStateSnapshot? Load()
    {
        try
        {
            if (!File.Exists(AppPaths.SnapshotFile)) return null;
            return JsonSerializer.Deserialize<WindowsStateSnapshot>(File.ReadAllText(AppPaths.SnapshotFile), SettingsStore.JsonOptions);
        }
        catch (Exception ex)
        {
            Log.Error("Snapshot konnte nicht gelesen werden.", ex);
            return null;
        }
    }

    /// <summary>Sichert den aktuellen Windows-Zustand – aber nur, wenn noch kein Snapshot existiert.
    /// So bleibt immer der Zustand von VOR der ersten Änderung erhalten.</summary>
    public static WindowsStateSnapshot CaptureIfMissing()
    {
        var existing = Load();
        if (existing is not null) return existing;

        var snap = new WindowsStateSnapshot
        {
            CapturedAt = DateTime.Now,
            EnableTransparency = WindowsSettings.ReadPersonalize("EnableTransparency"),
            AppsUseLightTheme = WindowsSettings.ReadPersonalize("AppsUseLightTheme"),
            SystemUsesLightTheme = WindowsSettings.ReadPersonalize("SystemUsesLightTheme"),
            TaskbarAutoHide = Taskbar.GetAutoHide(),
        };
        Directory.CreateDirectory(AppPaths.RoamingDir);
        File.WriteAllText(AppPaths.SnapshotFile, JsonSerializer.Serialize(snap, SettingsStore.JsonOptions));
        Log.Info($"Windows-Originalzustand gesichert: {snap}");
        return snap;
    }

    private static void Save(WindowsStateSnapshot s)
    {
        Directory.CreateDirectory(AppPaths.RoamingDir);
        File.WriteAllText(AppPaths.SnapshotFile, JsonSerializer.Serialize(s, SettingsStore.JsonOptions));
    }

    private static WindowsStateSnapshot ReadLive() => new()
    {
        CapturedAt = DateTime.Now,
        EnableTransparency = WindowsSettings.ReadPersonalize("EnableTransparency"),
        AppsUseLightTheme = WindowsSettings.ReadPersonalize("AppsUseLightTheme"),
        SystemUsesLightTheme = WindowsSettings.ReadPersonalize("SystemUsesLightTheme"),
        TaskbarAutoHide = Taskbar.GetAutoHide(),
        Cursors = WindowsSettings.ReadCursors(),
        SessionActive = true,
    };

    /// <summary>
    /// Beim Start: Wurde GlassDesk zuletzt sauber beendet, gilt der aktuelle Windows-Zustand als
    /// "normal" und wird neu gesichert. Nach einem Absturz bleibt der alte Originalzustand erhalten.
    /// </summary>
    public static void BeginSession()
    {
        var snap = Load();
        if (snap is null || snap.SessionActive == false) { Save(ReadLive()); Log.Info("Windows-Zustand für diese Sitzung gesichert."); return; }
        Save(snap with { SessionActive = true, Cursors = snap.Cursors ?? WindowsSettings.ReadCursors() });
    }

    /// <summary>Beim Beenden: Windows wieder genau so herstellen, wie es vor GlassDesk war.</summary>
    public static IReadOnlyList<StepResult> EndSession() => Restore(new RestoreOptions { RemoveAutostart = false, ResetSettings = false });

    /// <summary>Sichert das Zeigerschema, falls noch nicht geschehen (vor dem ersten Ändern aufrufen).</summary>
    public static void CaptureCursorsIfMissing()
    {
        var snap = CaptureIfMissing();
        if (snap.Cursors is not null) return;
        var updated = snap with { Cursors = WindowsSettings.ReadCursors() };
        File.WriteAllText(AppPaths.SnapshotFile, JsonSerializer.Serialize(updated, SettingsStore.JsonOptions));
        Log.Info("Original-Mauszeiger gesichert.");
    }

    public static IReadOnlyList<StepResult> Restore(RestoreOptions o)
    {
        var results = new List<StepResult>();
        var snap = Load();

        if (o.ShowTaskbar) results.Add(Run("Taskleiste einblenden", () =>
        {
            var (ok, total) = Taskbar.SetVisible(true);
            if (total == 0) return new("Taskleiste einblenden", false, "Keine Taskleiste gefunden (läuft der Explorer?).");
            return new("Taskleiste einblenden", ok == total, ok == total ? $"{total} Taskleiste(n) sichtbar." : $"Nur {ok} von {total} sichtbar.");
        }));

        // Wallpaper Engine im Hintergrund: die Windows-Desktopsymbole waren nur ausgeblendet
        if (o.ShowTaskbar) results.Add(Run("Desktopsymbole von Windows", () =>
        {
            if (!DesktopIcons.WindowsWantsIcons()) return new("Desktopsymbole von Windows", true, "In Windows ausgeschaltet – unverändert.");
            if (DesktopIcons.IsVisible()) return new("Desktopsymbole von Windows", true, "Bereits sichtbar.");
            bool ok = DesktopIcons.SetVisible(true);
            return new("Desktopsymbole von Windows", ok, ok ? "Wieder eingeblendet." : "Schreibtisch nicht gefunden (läuft der Explorer?).");
        }));

        if (o.RestoreTaskbarAutoHide) results.Add(Run("Automatisches Ausblenden", () =>
        {
            if (snap?.TaskbarAutoHide is not bool wanted) return new("Automatisches Ausblenden", true, "Kein Originalwert gesichert – unverändert.");
            if (Taskbar.GetAutoHide() == wanted) return new("Automatisches Ausblenden", true, "Bereits im Originalzustand.");
            bool ok = Taskbar.SetAutoHide(wanted);
            return new("Automatisches Ausblenden", ok, ok ? $"Auf {(wanted ? "an" : "aus")} zurückgesetzt." : "Windows hat die Änderung nicht übernommen.");
        }));

        if (o.RestoreThemeSettings) results.Add(Run("Farbmodus & Transparenz", () =>
        {
            if (snap is null) return new("Farbmodus & Transparenz", true, "Kein Snapshot vorhanden – unverändert.");
            var changed = new List<string>();
            var failed = new List<string>();
            void RestoreValue(string name, int? original)
            {
                if (original is not int v) return;
                if (WindowsSettings.ReadPersonalize(name) == v) return;
                WindowsSettings.WritePersonalize(name, v);
                if (WindowsSettings.ReadPersonalize(name) == v) changed.Add(name); else failed.Add(name);
            }
            RestoreValue("EnableTransparency", snap.EnableTransparency);
            RestoreValue("AppsUseLightTheme", snap.AppsUseLightTheme);
            RestoreValue("SystemUsesLightTheme", snap.SystemUsesLightTheme);
            if (changed.Count > 0) WindowsSettings.BroadcastThemeChange();
            if (failed.Count > 0) return new("Farbmodus & Transparenz", false, "Fehlgeschlagen: " + string.Join(", ", failed));
            return new("Farbmodus & Transparenz", true, changed.Count == 0 ? "Bereits im Originalzustand." : "Zurückgesetzt: " + string.Join(", ", changed));
        }));

        if (o.RestoreCursors) results.Add(Run("Mauszeiger", () =>
        {
            if (snap?.Cursors is not { Count: > 0 } original) return new("Mauszeiger", true, "Mauszeiger wurden nie verändert.");
            var current = WindowsSettings.ReadCursors();
            if (original.All(kv => current.TryGetValue(kv.Key, out var v) && string.Equals(v, kv.Value, StringComparison.OrdinalIgnoreCase)))
                return new("Mauszeiger", true, "Bereits im Originalzustand.");
            WindowsSettings.WriteCursors(original);
            var after = WindowsSettings.ReadCursors();
            bool ok = original.All(kv => after.TryGetValue(kv.Key, out var v) && string.Equals(v, kv.Value, StringComparison.OrdinalIgnoreCase));
            return new("Mauszeiger", ok, ok ? "Original-Mauszeiger wiederhergestellt." : "Nicht alle Zeiger konnten zurückgesetzt werden.");
        }));

        if (o.RemoveAutostart) results.Add(Run("Autostart entfernen", () =>
        {
            if (WindowsSettings.ReadRunValue(AppPaths.AutostartValueName) is null) return new("Autostart entfernen", true, "Kein Autostart-Eintrag vorhanden.");
            WindowsSettings.RemoveRunValue(AppPaths.AutostartValueName);
            bool ok = WindowsSettings.ReadRunValue(AppPaths.AutostartValueName) is null;
            return new("Autostart entfernen", ok, ok ? "Eintrag entfernt." : "Eintrag konnte nicht entfernt werden.");
        }));

        if (o.ResetSettings) results.Add(Run("Einstellungen zurücksetzen", () =>
        {
            var backup = SettingsStore.MoveToBackup(AppPaths.SettingsFile);
            return new("Einstellungen zurücksetzen", true, backup is null ? "Es gab keine eigenen Einstellungen." : $"Gesichert nach {backup}");
        }));

        if (o.ShowTaskbar && o.RestoreTaskbarAutoHide && o.RestoreThemeSettings && o.RestoreCursors && snap is not null)
        {
            try { Save(snap with { SessionActive = false }); }
            catch (Exception ex) { Log.Warn("Sitzungsstatus nicht gespeichert", ex); }
        }

        foreach (var r in results) Log.Info($"Wiederherstellung: {r.Name} → {(r.Success ? "OK" : "FEHLER")}: {r.Message}");
        return results;
    }

    private static StepResult Run(string name, Func<StepResult> step)
    {
        try { return step(); }
        catch (Exception ex)
        {
            Log.Error($"Schritt '{name}' fehlgeschlagen", ex);
            return new StepResult(name, false, ex.Message);
        }
    }
}
