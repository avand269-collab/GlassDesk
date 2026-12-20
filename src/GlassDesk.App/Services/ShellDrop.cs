using System.IO;
using System.Runtime.InteropServices;
using System.Windows;

namespace GlassDesk.App.Services;

/// <summary>
/// Liest gezogene Shell-Objekte (Format „Shell IDList Array“), z. B. Apps aus dem Startmenü.
/// Ergebnis: Dateipfade oder „shell:AppsFolder\…“ für Store-Apps.
/// </summary>
public static class ShellDrop
{
    [DllImport("shell32.dll")] private static extern nint ILCombine(nint parent, nint child);
    [DllImport("shell32.dll")] private static extern void ILFree(nint pidl);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHGetNameFromIDList(nint pidl, uint sigdn, out nint name);
    private const uint SIGDN_DESKTOPABSOLUTEPARSING = 0x80028000, SIGDN_FILESYSPATH = 0x80058000;
    private const string AppsFolderGuid = "::{4234D49B-0245-4DF3-B780-3893943456E1}\\";

    public static List<string> Targets(IDataObject data)
    {
        var result = new List<string>();
        try
        {
            if (!data.GetDataPresent("Shell IDList Array") || data.GetData("Shell IDList Array") is not MemoryStream ms) return result;
            var bytes = ms.ToArray();
            var mem = Marshal.AllocHGlobal(bytes.Length);
            try
            {
                Marshal.Copy(bytes, 0, mem, bytes.Length);
                // CIDA: Anzahl, dann Offsets – [0] ist der Elternordner, danach die Einträge
                int count = Marshal.ReadInt32(mem);
                nint parent = mem + Marshal.ReadInt32(mem, 4);
                for (int i = 1; i <= count; i++)
                {
                    nint child = mem + Marshal.ReadInt32(mem, 4 + i * 4);
                    nint full = ILCombine(parent, child);
                    if (full == 0) continue;
                    try
                    {
                        if (Name(full, SIGDN_FILESYSPATH) is { } path && (File.Exists(path) || Directory.Exists(path))) { result.Add(path); continue; }
                        if (Name(full, SIGDN_DESKTOPABSOLUTEPARSING) is { } parsing)
                        {
                            if (parsing.StartsWith(AppsFolderGuid, StringComparison.OrdinalIgnoreCase))
                                result.Add("shell:AppsFolder\\" + parsing[AppsFolderGuid.Length..]);
                            else if (File.Exists(parsing) || Directory.Exists(parsing))
                                result.Add(parsing);
                        }
                    }
                    finally { ILFree(full); }
                }
            }
            finally { Marshal.FreeHGlobal(mem); }
        }
        catch (Exception ex) { GlassDesk.Core.Log.Warn("Gezogenes Shell-Objekt nicht lesbar", ex); }
        return result;
    }

    private static string? Name(nint pidl, uint kind)
    {
        if (SHGetNameFromIDList(pidl, kind, out var p) != 0 || p == 0) return null;
        try { return Marshal.PtrToStringUni(p); }
        finally { Marshal.FreeCoTaskMem(p); }
    }
}
