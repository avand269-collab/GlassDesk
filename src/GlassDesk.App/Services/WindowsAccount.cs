using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Windows.Media;
using Microsoft.Win32;

namespace GlassDesk.App.Services;

/// <summary>Das angemeldete Windows-Konto: Name, E-Mail und Kontobild – nur gelesen, nichts wird verändert.</summary>
public static class WindowsAccount
{
    [DllImport("secur32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetUserNameEx(int format, StringBuilder name, ref uint size);
    private const int NameDisplay = 3;

    public static string DisplayName
    {
        get
        {
            try
            {
                uint size = 256;
                var sb = new StringBuilder((int)size);
                if (GetUserNameEx(NameDisplay, sb, ref size) && sb.Length > 0) return sb.ToString();
            }
            catch (Exception) { }
            return Environment.UserName;
        }
    }

    /// <summary>E-Mail des Microsoft-Kontos, falls eines angemeldet ist.</summary>
    public static string? Email
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\IdentityCRL\UserExtendedProperties");
                return key?.GetSubKeyNames().FirstOrDefault(n => n.Contains('@'));
            }
            catch (Exception) { return null; }
        }
    }

    /// <summary>Kontobild, wie es Windows in den Einstellungen zeigt (oder null).</summary>
    public static ImageSource? Picture(int size = 96)
    {
        try
        {
            var sid = WindowsIdentity.GetCurrent().User?.Value;
            if (sid is null) return null;
            using var key = Registry.LocalMachine.OpenSubKey($@"SOFTWARE\Microsoft\Windows\CurrentVersion\AccountPicture\Users\{sid}");
            foreach (var name in new[] { "Image192", "Image208", "Image240", "Image448", "Image96" })
                if (key?.GetValue(name) is string path && File.Exists(path))
                    return IconService.LoadImageFile(path, size);
        }
        catch (Exception) { }
        return null;
    }

    public static string Initials
    {
        get
        {
            var parts = DisplayName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return string.Concat(parts.Take(2).Select(p => char.ToUpperInvariant(p[0])));
        }
    }

    /// <summary>Modell des PCs bzw. Mainboards (z. B. "MS-7E26").</summary>
    public static string? Model()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");
            var product = key?.GetValue("SystemProductName") as string;
            if (!string.IsNullOrWhiteSpace(product) && !product.Contains("To be filled", StringComparison.OrdinalIgnoreCase)) return product.Trim();
            return (key?.GetValue("BaseBoardProduct") as string)?.Trim();
        }
        catch (Exception) { return null; }
    }
}
