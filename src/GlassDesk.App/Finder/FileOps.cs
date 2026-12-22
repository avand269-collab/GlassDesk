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
        var moved = new List<(string From, string To)>();
        var created = new List<string>();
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
                bool existed = FileUndo.Exists(dest);
                if (Directory.Exists(src))
                {
                    if (dest.StartsWith(src.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
                    {
                        Windows.MacAlert.Show(null, "Nicht möglich", "Ein Ordner kann nicht in sich selbst kopiert werden.", Windows.AlertKind.Warning);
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
                // Im Konfliktdialog kann man abbrechen oder zusammenführen: nur Eindeutiges lässt sich widerrufen
                bool done = FileUndo.Exists(dest) && !(move && FileUndo.Exists(src));
                Log.Info($"{(!done ? "Abgebrochen oder unvollständig" : move ? "Verschoben" : "Kopiert")}: {src} → {dest}");
                if (!done || existed) continue;
                if (move) moved.Add((src.TrimEnd('\\'), dest)); else created.Add(dest);
            }
            catch (Exception ex) { Error($"„{Path.GetFileName(src)}“ konnte nicht {(move ? "verschoben" : "kopiert")} werden", ex); }
        }
        FileUndo.Moved("Verschieben", moved);
        FileUndo.Created("Kopieren", created);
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
        var trash = Services.IconService.GetTrashIcon(full: true);
        var icon = trash.Wait(400) ? trash.Result : null;
        bool bin = paths.All(FileUndo.HasRecycleBin);
        if (!(bin
            ? Windows.MacAlert.Ask(owner, $"{what} in den Papierkorb legen?", "Du kannst sie dort jederzeit wiederherstellen.", "In den Papierkorb", destructive: true, icon: icon)
            : Windows.MacAlert.Ask(owner, $"{what} endgültig löschen?", "Auf diesem Laufwerk gibt es keinen Papierkorb. Das lässt sich nicht widerrufen.", "Endgültig löschen", destructive: true, icon: icon))) return false;

        var gone = new List<string>();
        foreach (var p in paths)
        {
            try
            {
                if (Directory.Exists(p)) FileSystem.DeleteDirectory(p, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.DoNothing);
                else if (File.Exists(p)) FileSystem.DeleteFile(p, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.DoNothing);
                if (FileUndo.Exists(p)) { Log.Warn($"Nicht gelöscht: {p}"); continue; }
                if (FileUndo.HasRecycleBin(p)) gone.Add(p.TrimEnd('\\'));
                Log.Info($"{(FileUndo.HasRecycleBin(p) ? "In den Papierkorb" : "Endgültig gelöscht")}: {p}");
            }
            catch (Exception ex) { Error($"„{Path.GetFileName(p)}“ konnte nicht in den Papierkorb gelegt werden", ex); }
        }
        FileUndo.Trashed(gone);
        return true;
    }

    /// <summary>Prüft einen neuen Namen und benennt um. Gibt den neuen Pfad oder null zurück.</summary>
    public static string? Rename(string path, string newName)
    {
        newName = newName.Trim();
        if (newName.Length == 0) return null;
        if (newName.IndexOfAny(Invalid) >= 0)
        {
            Windows.MacAlert.Show(null, "Name nicht möglich", "Der Name darf diese Zeichen nicht enthalten:  \\ / : * ? \" < > |", Windows.AlertKind.Warning);
            return null;
        }
        var dir = Path.GetDirectoryName(path.TrimEnd('\\'))!;
        var dest = Path.Combine(dir, newName);
        if (string.Equals(dest, path, StringComparison.Ordinal)) return path;
        bool caseOnly = string.Equals(dest, path, StringComparison.OrdinalIgnoreCase);
        if (!caseOnly && (File.Exists(dest) || Directory.Exists(dest)))
        {
            Windows.MacAlert.Show(null, "Name schon vergeben", $"Der Name „{newName}“ wird bereits verwendet. Bitte wähle einen anderen.", Windows.AlertKind.Warning);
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
            FileUndo.Moved("Umbenennen", [(path.TrimEnd('\\'), dest)]);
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
        Windows.MacAlert.Show(null, what, ex.Message, Windows.AlertKind.Warning);
    }
}
