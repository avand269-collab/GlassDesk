using Microsoft.Win32;

namespace GlassDesk.Interop;

/// <summary>Benutzerbezogene Windows-Einstellungen (nur HKCU, keine Admin-Rechte).</summary>
public static class WindowsSettings
{
    public const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    public const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static int? ReadPersonalize(string name)
    {
        using var k = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
        return k?.GetValue(name) as int?;
    }

    public static void WritePersonalize(string name, int value)
    {
        using var k = Registry.CurrentUser.CreateSubKey(PersonalizeKey);
        k.SetValue(name, value, RegistryValueKind.DWord);
    }

    /// <summary>Teilt Explorer und allen Programmen mit, dass sich Farbmodus/Transparenz geändert haben.</summary>
    public static void BroadcastThemeChange()
    {
        const nint HWND_BROADCAST = 0xFFFF;
        const uint WM_SETTINGCHANGE = 0x001A;
        const uint SMTO_ABORTIFHUNG = 0x0002;
        Native.SendMessageTimeout(HWND_BROADCAST, WM_SETTINGCHANGE, 0, "ImmersiveColorSet", SMTO_ABORTIFHUNG, 2000, out _);
    }

    // ---------------- Mauszeiger ----------------

    public const string CursorsKey = @"Control Panel\Cursors";
    public static readonly string[] CursorRoles =
    [
        "Arrow", "Help", "AppStarting", "Wait", "Crosshair", "IBeam", "NWPen", "No", "SizeNS", "SizeWE",
        "SizeNWSE", "SizeNESW", "SizeAll", "UpArrow", "Hand", "Pin", "Person",
    ];

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    private static extern bool SystemParametersInfo(uint action, uint param, nint pv, uint winIni);

    /// <summary>Liest das aktuelle Zeigerschema (inkl. "(Standard)" = "" und "Scheme Source").</summary>
    public static Dictionary<string, string> ReadCursors()
    {
        var map = new Dictionary<string, string>();
        using var k = Registry.CurrentUser.OpenSubKey(CursorsKey);
        if (k is null) return map;
        foreach (var role in CursorRoles.Append(""))
            map[role] = k.GetValue(role) as string ?? string.Empty;
        map["Scheme Source"] = (k.GetValue("Scheme Source") as int? ?? 0).ToString();
        return map;
    }

    public static void WriteCursors(IReadOnlyDictionary<string, string> map)
    {
        using var k = Registry.CurrentUser.CreateSubKey(CursorsKey);
        foreach (var (role, value) in map)
        {
            if (role == "Scheme Source") k.SetValue(role, int.TryParse(value, out var v) ? v : 0, RegistryValueKind.DWord);
            else k.SetValue(role, value, RegistryValueKind.ExpandString);
        }
        // SPI_SETCURSORS lädt die Zeiger sofort neu.
        SystemParametersInfo(0x0057, 0, 0, 0x01 | 0x02);
    }

    public static string? ReadRunValue(string name)
    {
        using var k = Registry.CurrentUser.OpenSubKey(RunKey);
        return k?.GetValue(name) as string;
    }

    public static void WriteRunValue(string name, string command)
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        k.SetValue(name, command, RegistryValueKind.String);
    }

    public static void RemoveRunValue(string name)
    {
        using var k = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
        k?.DeleteValue(name, throwOnMissingValue: false);
    }
}

public static class WindowStyles
{
    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TOOLWINDOW = 0x00000080;
    private const long WS_EX_APPWINDOW = 0x00040000;
    private const long WS_EX_NOACTIVATE = 0x08000000;

    public static void SetToolWindow(nint hwnd, bool tool)
    {
        long ex = Native.GetWindowLongPtr(hwnd, GWL_EXSTYLE);
        ex = tool ? (ex | WS_EX_TOOLWINDOW) & ~WS_EX_APPWINDOW : ex & ~WS_EX_TOOLWINDOW;
        Native.SetWindowLongPtr(hwnd, GWL_EXSTYLE, (nint)ex);
    }

    /// <summary>Mausklicks gehen durch das Fenster hindurch (z. B. für das Bild beim Ziehen).</summary>
    public static void SetClickThrough(nint hwnd)
    {
        long ex = Native.GetWindowLongPtr(hwnd, GWL_EXSTYLE);
        Native.SetWindowLongPtr(hwnd, GWL_EXSTYLE, (nint)(ex | 0x20 /* WS_EX_TRANSPARENT */ | 0x80000 /* WS_EX_LAYERED */));
    }

    public static void SetNoActivate(nint hwnd, bool noActivate)
    {
        long ex = Native.GetWindowLongPtr(hwnd, GWL_EXSTYLE);
        ex = noActivate ? ex | WS_EX_NOACTIVATE : ex & ~WS_EX_NOACTIVATE;
        Native.SetWindowLongPtr(hwnd, GWL_EXSTYLE, (nint)ex);
    }
}
