using System.Diagnostics;
using System.IO;
using GlassDesk.Core;

namespace GlassDesk.App.Services;

/// <summary>Ein Eintrag im Dock (angeheftet oder gerade laufend).</summary>
public sealed class DockApp
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Launch { get; init; }
    public string? ExePath { get; init; }
    public string? AppId { get; init; }                 // Store-Apps und "Einstellungen"
    public string? IconShellPath { get; init; }
    public required string IconKey { get; init; }
    public string? Glyph { get; init; }
    public bool IsPinned { get; set; }
    public bool IsWindowsPin { get; set; }
}

/// <summary>Findet Programme und liest die in Windows angehefteten Apps.</summary>
public static class AppCatalog
{
    public const string Finder = "glassdesk:finder";
    public const string Settings = "glassdesk:settings";
    public const string Calendar = "glassdesk:calendar";
    public const string WindowsSettingsAppId = "windows.immersivecontrolpanel_cw5n1h2txyewy!microsoft.windows.immersivecontrolpanel";
    private static readonly string WinDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    public static string ExplorerPath => Path.Combine(WinDir, "explorer.exe");

    public static string WindowsPinFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");

    /// <summary>Die an der Windows-Taskleiste angehefteten Apps (außer dem Explorer – das ist der Finder).</summary>
    public static List<string> WindowsPins()
    {
        var list = new List<string>();
        try
        {
            if (!Directory.Exists(WindowsPinFolder)) return list;
            foreach (var lnk in Directory.EnumerateFiles(WindowsPinFolder, "*.lnk").OrderBy(f => File.GetCreationTimeUtc(f)))
            {
                var target = ResolveShortcut(lnk);
                if (IsExplorer(target) || Path.GetFileNameWithoutExtension(lnk).Contains("Explorer", StringComparison.OrdinalIgnoreCase)) continue;
                list.Add(lnk);
            }
        }
        catch (Exception ex) { Log.Warn("Angeheftete Apps nicht lesbar", ex); }
        foreach (var id in StorePins())
            if (!list.Contains(@"shell:AppsFolder\" + id, StringComparer.OrdinalIgnoreCase)) list.Add(@"shell:AppsFolder\" + id);
        return list;
    }

    private static readonly System.Text.RegularExpressions.Regex AppUserModelId =
        new(@"[A-Za-z0-9][A-Za-z0-9.\-]*_[a-z0-9]{13}![A-Za-z0-9][A-Za-z0-9.\-_]*", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>
    /// Store-Apps (z. B. aus dem Microsoft Store installierte Programme) haben keine Verknüpfung im Pin-Ordner.
    /// Windows merkt sie sich in der Taskleisten-Liste unter HKCU; daraus werden nur die App-Kennungen gelesen.
    /// </summary>
    private static List<string> StorePins()
    {
        var ids = new List<string>();
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Taskband");
            if (key?.GetValue("Favorites") is not byte[] data) return ids;
            foreach (int offset in new[] { 0, 1 })
            {
                if (data.Length <= offset + 1) continue;
                var text = System.Text.Encoding.Unicode.GetString(data, offset, (data.Length - offset) & ~1);
                foreach (System.Text.RegularExpressions.Match m in AppUserModelId.Matches(text))
                    if (!ids.Contains(m.Value, StringComparer.OrdinalIgnoreCase) && !m.Value.Contains("immersivecontrolpanel", StringComparison.OrdinalIgnoreCase)) ids.Add(m.Value);
            }
        }
        catch (Exception ex) { Log.Warn("Store-Pins nicht lesbar", ex); }
        return ids;
    }

    public static List<string> DefaultPinned()
    {
        var list = new List<string>();
        foreach (var candidate in new[]
        {
            @"C:\Program Files\Google\Chrome\Application\chrome.exe",
            @"C:\Program Files (x86)\Google\Chrome\Application\chrome.exe",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Google\Chrome\Application\chrome.exe"),
        })
        {
            if (File.Exists(candidate)) { list.Add(candidate); break; }
        }
        list.Add("ms-settings:");
        list.Add(Settings);
        return list;
    }

    public static DockApp Resolve(string entry)
    {
        if (entry.Equals(Finder, StringComparison.OrdinalIgnoreCase))
            return new DockApp { Id = Finder, Name = "Explore 26", Launch = Finder, IconKey = Finder, Glyph = "\uE8B7" };

        if (entry.Equals(Settings, StringComparison.OrdinalIgnoreCase))
            return new DockApp { Id = Settings, Name = "GlassDesk", Launch = Settings, IconKey = Settings, Glyph = "\uE790" };

        if (entry.Equals(Calendar, StringComparison.OrdinalIgnoreCase))
            return new DockApp { Id = Calendar, Name = "Kalender", Launch = Calendar, IconKey = Calendar, Glyph = "\uE787" };

        if (entry.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase))
            return new DockApp
            {
                Id = entry, Name = "Einstellungen", Launch = entry, AppId = WindowsSettingsAppId,
                IconShellPath = @"shell:AppsFolder\" + WindowsSettingsAppId, IconKey = "ms-settings:", Glyph = "\uE713",
            };

        if (entry.StartsWith(@"shell:AppsFolder\", StringComparison.OrdinalIgnoreCase))
        {
            var id = entry[@"shell:AppsFolder\".Length..];
            return new DockApp { Id = entry, Name = id.Split('!')[0].Split('_')[0].Split('.').Last(), Launch = entry, AppId = id, IconShellPath = entry, IconKey = id.Split('!')[0].Split('_')[0], Glyph = "\uE737" };
        }

        var target = entry.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? ResolveShortcut(entry) ?? entry : entry;
        bool isLink = !ReferenceEquals(target, entry);
        return new DockApp
        {
            Id = entry,
            Name = isLink ? Path.GetFileNameWithoutExtension(entry) : DisplayName(target, entry),
            Launch = entry,
            ExePath = target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? target : null,
            IconShellPath = entry,
            IconKey = Path.GetFileNameWithoutExtension(target),
            Glyph = "\uE737",
        };
    }

    public static DockApp FromRunning(string exePath) => Resolve(exePath);

    /// <summary>Laufende Store-App, die nicht angeheftet ist.</summary>
    public static DockApp FromAppId(string appId, string title) => new()
    {
        Id = @"shell:AppsFolder\" + appId, Name = string.IsNullOrWhiteSpace(title) ? appId.Split('!')[0] : title,
        Launch = @"shell:AppsFolder\" + appId, AppId = appId, IconShellPath = @"shell:AppsFolder\" + appId,
        IconKey = appId.Split('!')[0].Split('_')[0], Glyph = "\uE737",
    };

    public static bool IsExplorer(string? exePath) =>
        exePath is not null && exePath.Equals(ExplorerPath, StringComparison.OrdinalIgnoreCase);

    public static string DisplayName(string exePath, string? fallbackEntry = null)
    {
        if (IsExplorer(exePath)) return "Explore 26";
        try
        {
            if (File.Exists(exePath) && exePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                var info = FileVersionInfo.GetVersionInfo(exePath);
                var name = !string.IsNullOrWhiteSpace(info.FileDescription) ? info.FileDescription : info.ProductName;
                if (!string.IsNullOrWhiteSpace(name) && name.Length <= 40) return name.Trim().Replace(".exe", "", StringComparison.OrdinalIgnoreCase);
            }
        }
        catch (Exception) { }
        return Path.GetFileNameWithoutExtension(fallbackEntry ?? exePath);
    }

    public static string? ResolveShortcut(string lnk)
    {
        try
        {
            var type = Type.GetTypeFromProgID("WScript.Shell");
            if (type is null) return null;
            dynamic shell = Activator.CreateInstance(type)!;
            try
            {
                dynamic sc = shell.CreateShortcut(lnk);
                string target = sc.TargetPath;
                return string.IsNullOrWhiteSpace(target) ? null : target;
            }
            finally { System.Runtime.InteropServices.Marshal.ReleaseComObject(shell); }
        }
        catch (Exception ex)
        {
            Log.Warn($"Verknüpfung nicht lesbar: {lnk}", ex);
            return null;
        }
    }
}
