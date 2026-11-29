using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Windows;
using GlassDesk.Core;
using Microsoft.VisualBasic.FileIO;

namespace GlassDesk.App.Finder;

/// <summary>
/// Dateioperationen über die Windows-eigenen Routinen (mit Fortschritts- und
/// Konfliktdialogen). Löschen geht immer in den Papierkorb und wird vorher bestätigt.
/// </summary>
public static class FileOps
{
    private static readonly char[] Invalid = Path.GetInvalidFileNameChars();

    // ---------------- Zwischenablage (kompatibel mit dem Windows-Explorer) ----------------

    public static void CopyToClipboard(IEnumerable<string> paths, bool cut)
    {
        var list = new StringCollection();
        foreach (var p in paths) list.Add(p);
        if (list.Count == 0) return;
        var data = new DataObject();
        data.SetFileDropList(list);
        // "Preferred DropEffect": 2 = Verschieben (Ausschneiden), 5 = Kopieren
        data.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes(cut ? 2 : 5)));
        Clipboard.SetDataObject(data, true);
    }

    public static bool ClipboardHasFiles()
    {
        try { return Clipboard.ContainsFileDropList(); } catch { return false; }
    }

    public static void Paste(string targetDir)
    {
        try
        {
            if (!Clipboard.ContainsFileDropList()) return;
            var files = Clipboard.GetFileDropList().Cast<string>().ToList();
            bool cut = false;
            if (Clipboard.GetData("Preferred DropEffect") is MemoryStream ms && ms.Length >= 4)
            {
                var b = new byte[4];
                ms.Read(b, 0, 4);
                cut = (BitConverter.ToInt32(b, 0) & 2) != 0;
            }
            Transfer(files, targetDir, move: cut);
            if (cut) Clipboard.Clear();
        }
        catch (Exception ex) { Error("Einsetzen fehlgeschlagen", ex); }
    }

    /// <summary>Kopiert oder verschiebt Dateien/Ordner nach targetDir (Windows zeigt Fortschritt und Konflikte).</summary>
    public static void Transfer(IEnumerable<string> sources, string targetDir, bool move)
    {
        foreach (var src in sources)
        {
            try
            {
                var name = Path.GetFileName(src.TrimEnd('\\'));
                var dest = Path.Combine(targetDir, name);
                if (string.Equals(Path.GetDirectoryName(src.TrimEnd('\\')), targetDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                {
                    if (move) continue; // in denselben Ordner verschieben = nichts tun
                    dest = UniqueName(targetDir, name, " Kopie");
                }
                if (Directory.Exists(src))
                {
                    if (dest.StartsWith(src.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
                    {
                        MessageBox.Show("Ein Ordner kann nicht in sich selbst kopiert werden.", "Explore 26", MessageBoxButton.OK, MessageBoxImage.Warning);
                        continue;
                    }
                    if (move) FileSystem.MoveDirectory(src, dest, UIOption.AllDialogs, UICancelOption.DoNothing);
                    else FileSystem.CopyDirectory(src, dest, UIOption.AllDialogs, UICancelOption.DoNothing);
                }
                else if (File.Exists(src))
                {
                    if (move) FileSystem.MoveFile(src, dest, UIOption.AllDialogs, UICancelOption.DoNothing);
                    else FileSystem.CopyFile(src, dest, UIOption.AllDialogs, UICancelOption.DoNothing);
                }
                Log.Info($"{(move ? "Verschoben" : "Kopiert")}: {src} → {dest}");
            }
            catch (Exception ex) { Error($"„{Path.GetFileName(src)}“ konnte nicht {(move ? "verschoben" : "kopiert")} werden", ex); }
        }
    }

    public static void Duplicate(IEnumerable<string> paths)
    {
        foreach (var p in paths)
        {
            var dir = Path.GetDirectoryName(p.TrimEnd('\\'));
            if (dir is not null) Transfer([p], dir, move: false);
        }
    }

    public static string UniqueName(string dir, string name, string suffix)
    {
        var baseName = Path.GetFileNameWithoutExtension(name);
        var ext = Path.GetExtension(name);
        if (Directory.Exists(Path.Combine(dir, name))) { baseName = name; ext = string.Empty; }
        var candidate = Path.Combine(dir, $"{baseName}{suffix}{ext}");
        for (int i = 2; File.Exists(candidate) || Directory.Exists(candidate); i++)
            candidate = Path.Combine(dir, $"{baseName}{suffix} {i}{ext}");
        return candidate;
    }

    /// <summary>In den Papierkorb legen – mit Rückfrage, nie endgültig löschen.</summary>
    public static bool MoveToTrash(IReadOnlyList<string> paths, Window? owner)
    {
        if (paths.Count == 0) return false;
        var what = paths.Count == 1 ? $"„{Path.GetFileName(paths[0].TrimEnd('\\'))}“" : $"{paths.Count} Objekte";
        var answer = owner is null
            ? MessageBox.Show($"{what} in den Papierkorb legen?\n\nDu kannst sie dort jederzeit wiederherstellen.", "In den Papierkorb legen", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No)
            : MessageBox.Show(owner, $"{what} in den Papierkorb legen?\n\nDu kannst sie dort jederzeit wiederherstellen.", "In den Papierkorb legen", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return false;

        foreach (var p in paths)
        {
            try
            {
                if (Directory.Exists(p)) FileSystem.DeleteDirectory(p, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.DoNothing);
                else if (File.Exists(p)) FileSystem.DeleteFile(p, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.DoNothing);
                Log.Info($"In den Papierkorb: {p}");
            }
            catch (Exception ex) { Error($"„{Path.GetFileName(p)}“ konnte nicht in den Papierkorb gelegt werden", ex); }
        }
        return true;
    }

    /// <summary>Prüft einen neuen Namen und benennt um. Gibt den neuen Pfad oder null zurück.</summary>
    public static string? Rename(string path, string newName)
    {
        newName = newName.Trim();
        if (newName.Length == 0) return null;
        if (newName.IndexOfAny(Invalid) >= 0)
        {
            MessageBox.Show("Der Name darf diese Zeichen nicht enthalten:  \\ / : * ? \" < > |", "Umbenennen", MessageBoxButton.OK, MessageBoxImage.Warning);
            return null;
        }
        var dir = Path.GetDirectoryName(path.TrimEnd('\\'))!;
        var dest = Path.Combine(dir, newName);
        if (string.Equals(dest, path, StringComparison.Ordinal)) return path;
        bool caseOnly = string.Equals(dest, path, StringComparison.OrdinalIgnoreCase);
        if (!caseOnly && (File.Exists(dest) || Directory.Exists(dest)))
        {
            MessageBox.Show($"Der Name „{newName}“ wird bereits verwendet.", "Umbenennen", MessageBoxButton.OK, MessageBoxImage.Warning);
            return null;
        }
        try
        {
            if (Directory.Exists(path))
            {
                if (caseOnly) { var tmp = path + ".__gd_tmp"; Directory.Move(path, tmp); Directory.Move(tmp, dest); }
                else Directory.Move(path, dest);
            }
            else File.Move(path, dest);
            Log.Info($"Umbenannt: {path} → {dest}");
            return dest;
        }
        catch (Exception ex) { Error("Umbenennen fehlgeschlagen", ex); return null; }
    }

    public static string? NewFolder(string dir) => Services.ShellActions.CreateFolder(dir);

    public static void OpenWith(string path)
    {
        try { Process.Start(new ProcessStartInfo("rundll32.exe", $"shell32.dll,OpenAs_RunDLL {path}") { UseShellExecute = false })?.Dispose(); }
        catch (Exception ex) { Error("„Öffnen mit“ nicht verfügbar", ex); }
    }

    private static void Error(string what, Exception ex)
    {
        Log.Error(what, ex);
        MessageBox.Show($"{what}.\n\n{ex.Message}", "Explore 26", MessageBoxButton.OK, MessageBoxImage.Warning);
    }
}
