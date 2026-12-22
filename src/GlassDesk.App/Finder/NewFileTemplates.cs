using System.IO;
using GlassDesk.Core;
using Microsoft.Win32;

namespace GlassDesk.App.Finder;

/// <summary>
/// „Neues Dokument“ wie im Windows-Explorer: liest die ShellNew-Einträge aus der Registry
/// (leere Datei, Vorlage oder Startdaten) – dieselben Dateitypen, die Windows selbst anbietet.
/// </summary>
public static class NewFileTemplates
{
    public sealed record Template(string Extension, string Name, string? TemplateFile, byte[]? Data);

    private static readonly string[] Common = [".txt", ".rtf", ".docx", ".xlsx", ".pptx", ".odt", ".bmp", ".zip", ".contact"];
    private static List<Template>? _cache;

    public static IReadOnlyList<Template> Available()
    {
        if (_cache is not null) return _cache;
        var list = new List<Template>();
        foreach (var ext in Common)
        {
            try { if (Read(ext) is { } t) list.Add(t); }
            catch (Exception ex) { Log.Warn($"Vorlage {ext} nicht lesbar", ex); }
        }
        if (!list.Any(t => t.Extension == ".txt")) list.Insert(0, new Template(".txt", "Textdokument", null, null));
        return _cache = list;
    }

    private static Template? Read(string ext)
    {
        using var extKey = Registry.ClassesRoot.OpenSubKey(ext);
        if (extKey is null) return null;
        var progId = extKey.GetValue(null) as string;
        // ShellNew liegt entweder direkt unter der Endung oder unter der ProgID darunter
        using var shellNew = extKey.OpenSubKey("ShellNew") ?? (progId is null ? null : extKey.OpenSubKey(progId + "\\ShellNew"));
        if (shellNew is null) return null;

        string name = ext.TrimStart('.').ToUpperInvariant() + "-Datei";
        if (progId is not null)
        {
            using var prog = Registry.ClassesRoot.OpenSubKey(progId);
            if (prog?.GetValue(null) is string friendly && friendly.Length > 0) name = friendly;
        }
        string? file = null;
        byte[]? data = null;
        if (shellNew.GetValue("FileName") is string fn && fn.Length > 0)
        {
            file = Path.IsPathRooted(fn) ? Environment.ExpandEnvironmentVariables(fn) : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "ShellNew", fn);
            if (!File.Exists(file)) file = null;
        }
        else if (shellNew.GetValue("Data") is byte[] bytes) data = bytes;
        else if (shellNew.GetValue("Data") is string text) data = System.Text.Encoding.Default.GetBytes(text);
        else if (shellNew.GetValueNames().Contains("NullFile", StringComparer.OrdinalIgnoreCase)) data = [];
        else return null; // Befehle (Command) und Ähnliches bietet nur der Explorer selbst an
        return new Template(ext, name, file, data);
    }

    /// <summary>Legt „Neues Textdokument.txt“ usw. an und gibt den Pfad zurück.</summary>
    public static string? Create(string dir, Template t)
    {
        try
        {
            var path = FileOps.UniqueName(dir, $"Neues {t.Name}{t.Extension}", "");
            if (t.TemplateFile is not null) File.Copy(t.TemplateFile, path, overwrite: false);
            else File.WriteAllBytes(path, t.Data ?? []);
            Log.Info($"Neue Datei: {path}");
            FileUndo.Created("Neue Datei", [path]);
            return path;
        }
        catch (Exception ex) { Log.Warn($"Neue Datei in {dir}", ex); return null; }
    }
}
