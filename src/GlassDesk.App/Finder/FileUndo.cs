using System.IO;
using GlassDesk.Core;
using Microsoft.VisualBasic.FileIO;

namespace GlassDesk.App.Finder;

/// <summary>
/// Strg+Z für Dateiaktionen: verschieben, kopieren, umbenennen, neu anlegen, Papierkorb.
/// Es wird nur gemerkt, was nachweislich passiert ist, und nie etwas überschrieben oder endgültig gelöscht.
/// </summary>
public static class FileUndo
{
    private const int Limit = 50;
    private sealed record Entry(string Label, Func<bool> Undo);
    private static readonly LinkedList<Entry> Stack = new();

    public static bool CanUndo => Stack.Count > 0;
    public static string? NextLabel => Stack.Last?.Value.Label;
    public static void Clear() => Stack.Clear();

    public static void Push(string label, Func<bool> undo)
    {
        Stack.AddLast(new Entry(label, undo));
        if (Stack.Count > Limit) Stack.RemoveFirst();
    }

    /// <summary>Letzte Aktion zurücknehmen. false = es gab nichts oder es ging nicht vollständig.</summary>
    public static bool Undo()
    {
        if (Stack.Last is not { } last) return false;
        Stack.RemoveLast();
        try
        {
            bool ok = last.Value.Undo();
            Log.Info($"Widerrufen: {last.Value.Label} → {(ok ? "OK" : "nicht vollständig")}");
            if (!ok) Windows.MacAlert.Show(null, "Nicht vollständig widerrufen", "Mindestens ein Objekt wurde inzwischen verändert, verschoben oder am alten Ort gibt es schon etwas mit diesem Namen. Es wurde nichts überschrieben.", Windows.AlertKind.Warning);
            return ok;
        }
        catch (Exception ex)
        {
            Log.Error($"Widerrufen fehlgeschlagen: {last.Value.Label}", ex);
            Windows.MacAlert.Show(null, "Widerrufen fehlgeschlagen", ex.Message, Windows.AlertKind.Warning);
            return false;
        }
    }

    public static bool Exists(string p) => File.Exists(p) || Directory.Exists(p);

    // ---------------- Merken ----------------

    public static void Moved(string label, IReadOnlyList<(string From, string To)> items)
    {
        if (items.Count > 0) Push(label, () => items.Reverse().ToList().ConvertAll(i => MoveBack(i.To, i.From)).All(ok => ok));
    }

    public static void Created(string label, IReadOnlyList<string> paths)
    {
        if (paths.Count > 0) Push(label, () => paths.ToList().ConvertAll(RecycleCreated).All(ok => ok));
    }

    public static void Trashed(IReadOnlyList<string> paths)
    {
        if (paths.Count > 0) Push("In den Papierkorb legen", () => paths.ToList().ConvertAll(RestoreFromBin).All(ok => ok));
    }

    // ---------------- Zurücknehmen ----------------

    private static bool MoveBack(string now, string before)
    {
        bool caseOnly = string.Equals(now, before, StringComparison.OrdinalIgnoreCase);
        if (!Exists(now) || (!caseOnly && Exists(before)) || !Directory.Exists(Path.GetDirectoryName(before.TrimEnd('\\')))) return false;
        if (Directory.Exists(now))
        {
            if (caseOnly) { var tmp = now + ".__gd_tmp"; Directory.Move(now, tmp); Directory.Move(tmp, before); }
            else FileSystem.MoveDirectory(now, before, UIOption.OnlyErrorDialogs, UICancelOption.DoNothing);
        }
        else if (caseOnly) File.Move(now, before);
        else FileSystem.MoveFile(now, before, UIOption.OnlyErrorDialogs, UICancelOption.DoNothing);
        return Exists(before) && (caseOnly || !Exists(now));
    }

    private static bool RecycleCreated(string path)
    {
        if (!Exists(path)) return true; // schon weg – genau das war gewünscht
        if (!HasRecycleBin(path)) return false; // dort würde Windows endgültig löschen
        if (Directory.Exists(path)) FileSystem.DeleteDirectory(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.DoNothing);
        else FileSystem.DeleteFile(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.DoNothing);
        return !Exists(path);
    }

    /// <summary>USB-Sticks und Netzlaufwerke haben keinen Papierkorb: Windows löscht dort sofort endgültig.</summary>
    public static bool HasRecycleBin(string path)
    {
        try { return !path.StartsWith(@"\\") && Path.GetPathRoot(path) is { Length: > 0 } root && new DriveInfo(root).DriveType == DriveType.Fixed; }
        catch (Exception) { return false; }
    }

    private static bool RestoreFromBin(string original)
    {
        if (Exists(original) || FindInBin(original) is not { } stored) return false;
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
        foreach (dynamic item in shell.Namespace(10).Items())
        {
            if (!string.Equals((string)item.Path, stored, StringComparison.OrdinalIgnoreCase)) continue;
            item.InvokeVerb("undelete");
            for (int i = 0; i < 50 && !Exists(original); i++) Thread.Sleep(40);
            return Exists(original);
        }
        return false;
    }

    /// <summary>Neuester Papierkorb-Eintrag, der ursprünglich an diesem Ort lag (Pfad der abgelegten Datei).</summary>
    private static string? FindInBin(string original)
    {
        var sid = System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value;
        var bin = Path.Combine(Path.GetPathRoot(original)!, "$Recycle.Bin", sid ?? "");
        if (!Directory.Exists(bin)) return null;
        (long Time, string Path)? best = null;
        foreach (var info in Directory.EnumerateFiles(bin, "$I*", new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = true }))
        {
            try
            {
                using var r = new BinaryReader(File.OpenRead(info));
                long version = r.ReadInt64();
                r.ReadInt64();
                long time = r.ReadInt64();
                int chars = version >= 2 ? r.ReadInt32() : 260;
                var path = System.Text.Encoding.Unicode.GetString(r.ReadBytes(chars * 2));
                int end = path.IndexOf('\0');
                if (end >= 0) path = path[..end];
                if (!string.Equals(path, original.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) || best is { } b && b.Time >= time) continue;
                best = (time, Path.Combine(bin, "$R" + Path.GetFileName(info)[2..]));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        }
        return best?.Path;
    }
}
