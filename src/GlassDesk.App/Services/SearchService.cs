using System.Data;
using System.Globalization;
using System.IO;
using System.Text.Json;
using GlassDesk.Core;

namespace GlassDesk.App.Services;

public enum ResultKind { App, File, Folder, Setting, Action, Calculator, Web, Clipboard }

public sealed class SearchResult
{
    public required ResultKind Kind { get; init; }
    public required string Title { get; init; }
    public string Subtitle { get; init; } = string.Empty;
    /// <summary>Was ausgeführt wird: Pfad, shell:AppsFolder\…, ms-settings:… oder eine Aktion.</summary>
    public string Target { get; init; } = string.Empty;
    public Action? Run { get; init; }
    public string? IconPath { get; init; }   // Shell-Pfad für das Symbol
    public string? Glyph { get; init; }      // Ersatz, wenn kein Symbol
    public double Score { get; set; }
}

/// <summary>
/// Spotlight-Suche: Programme (inkl. Store-Apps), Dateien und Ordner über den Windows-Suchindex,
/// Windows-Einstellungen, GlassDesk-Aktionen und ein Taschenrechner.
/// </summary>
public static class SearchService
{
    private static readonly StaWorker Worker = new("GlassDesk.Search");
    private static readonly string[] NonAppExtensions = [".url", ".txt", ".pdf", ".html", ".htm", ".chm", ".rtf", ".md", ".hlp", ".docx", ".doc", ".ini", ".log", ".xml", ".website"];
    private static List<SearchResult> _apps = new();
    private static DateTime _appsLoaded;
    private static Dictionary<string, int> _history = LoadHistory();
    private static string HistoryFile => Path.Combine(AppPaths.RoamingDir, "spotlight-verlauf.json");

    // ---------------- Programme ----------------

    /// <summary>Lädt alle Programme aus "shell:AppsFolder" (Startmenü + Store-Apps). Höchstens alle 2 Minuten.</summary>
    public static Task RefreshAppsAsync()
    {
        if ((DateTime.Now - _appsLoaded).TotalMinutes < 2 && _apps.Count > 0) return Task.CompletedTask;
        return Worker.Run(() =>
        {
            var list = new List<SearchResult>();
            try
            {
                var type = Type.GetTypeFromProgID("Shell.Application")!;
                dynamic shell = Activator.CreateInstance(type)!;
                dynamic folder = shell.NameSpace("shell:AppsFolder");
                foreach (dynamic item in folder.Items())
                {
                    string name = item.Name;
                    string id = item.Path;
                    if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(id)) continue;
                    if (name.Contains("uninstall", StringComparison.OrdinalIgnoreCase) || name.Contains("deinstall", StringComparison.OrdinalIgnoreCase)) continue;
                    if (NonAppExtensions.Contains(Path.GetExtension(id).ToLowerInvariant())) continue; // Hilfedateien, Links …
                    var parsing = @"shell:AppsFolder\" + id;
                    list.Add(new SearchResult { Kind = ResultKind.App, Title = name, Subtitle = "Programm", Target = parsing, IconPath = parsing });
                }
                System.Runtime.InteropServices.Marshal.ReleaseComObject(shell);
            }
            catch (Exception ex) { Log.Warn("Programmliste nicht lesbar", ex); }
            _apps = list.DistinctBy(a => a.Title, StringComparer.OrdinalIgnoreCase).ToList();
            _appsLoaded = DateTime.Now;
            return true;
        });
    }

    public static IReadOnlyList<SearchResult> AllApps => _apps;

    /// <summary>Programmliste aus dem Speicher nehmen; sie wird beim nächsten Öffnen neu gelesen.</summary>
    public static void ReleaseCaches()
    {
        _apps = new();
        _appsLoaded = default;
        _actions = null;
    }

    // ---------------- Hauptsuche ----------------

    public static async Task<List<SearchResult>> SearchAsync(string query, ResultKind? only, CancellationToken ct)
    {
        var results = QuickSearch(query, only);
        var files = await SearchFilesAsync(query, only, ct);
        int web = results.FindIndex(r => r.Kind == ResultKind.Web);
        results.InsertRange(web < 0 ? results.Count : web, files);
        return results;
    }

    /// <summary>Alles, was sofort da ist: Rechner, Programme, Aktionen und die Websuche.</summary>
    public static List<SearchResult> QuickSearch(string query, ResultKind? only)
    {
        query = query.Trim();
        var results = new List<SearchResult>();
        if (query.Length == 0) return results;

        if (only is null && Calculate(query) is { } calc) results.Add(calc);

        if (only is null or ResultKind.App)
            results.AddRange(Rank(_apps, query, 1000).Take(only is null ? 6 : 40));

        if (only is null or ResultKind.Action or ResultKind.Setting)
            results.AddRange(Rank(Actions(), query, 600).Take(only is null ? 4 : 30));


        if (only is null)
            results.Add(new SearchResult
            {
                Kind = ResultKind.Web,
                Title = $"Im Web nach „{query}“ suchen",
                Subtitle = "Standardbrowser",
                Glyph = "",
                Run = () => ShellActions.Launch("https://www.google.com/search?q=" + Uri.EscapeDataString(query)),
            });
        return results;
    }

    private static IEnumerable<SearchResult> Rank(IEnumerable<SearchResult> items, string query, double baseScore)
    {
        var q = query.ToLowerInvariant();
        foreach (var it in items)
        {
            var t = it.Title.ToLowerInvariant();
            double score;
            if (t == q) score = 100;
            else if (t.StartsWith(q)) score = 80;
            else if (t.Split(' ', '-', '.', '_').Any(w => w.StartsWith(q))) score = 60;
            else if (Initials(t).StartsWith(q)) score = 50;
            else if (t.Contains(q)) score = 30;
            else continue;
            score += Math.Min(40, _history.GetValueOrDefault(it.Target) * 4); // oft benutzt = weiter oben
            it.Score = baseScore + score;
            yield return it;
        }
    }

    private static string Initials(string t) => new(t.Split(' ', '-', '_').Where(w => w.Length > 0).Select(w => w[0]).ToArray());

    // ---------------- Dateien ----------------

    private static DateTime _indexDownUntil;
    private static Task<List<SearchResult>>? _indexBusy;

    /// <summary>
    /// Dateien und Ordner: zuerst der Windows-Suchindex (mit kurzer Frist). Hängt oder fehlt der Index,
    /// sucht Spotlight selbst in den eigenen Ordnern – die Suche bleibt nie leer, nur weil Windows hakt.
    /// </summary>
    public static async Task<List<SearchResult>> SearchFilesAsync(string query, ResultKind? only, CancellationToken ct)
    {
        query = query.Trim();
        if (query.Length == 0 || only is not (null or ResultKind.File or ResultKind.Folder)) return new();
        int max = only is null ? 14 : 60;
        if (DateTime.Now >= _indexDownUntil && _indexBusy is null or { IsCompleted: true })
        {
            var task = _indexBusy = Task.Run(() => QueryIndex(query, max));
            var done = await Task.WhenAny(task, Task.Delay(2500, ct));
            ct.ThrowIfCancellationRequested();
            if (done == task && task.Status == TaskStatus.RanToCompletion) return task.Result;
            var reason = task.IsFaulted ? task.Exception?.InnerException?.Message : "keine Antwort innerhalb von 2,5 s";
            Log.Warn($"Windows-Suchindex antwortet nicht ({reason}) – Spotlight sucht 5 Minuten lang selbst in den eigenen Ordnern.");
            _indexDownUntil = DateTime.Now.AddMinutes(5);
        }
        return await Task.Run(() => SearchFolders(query, max, ct), ct);
    }

    /// <summary>Ersatzsuche ohne Windows-Index: Name enthält den Suchbegriff, nur in den eigenen Ordnern, höchstens 1,5 s.</summary>
    private static List<SearchResult> SearchFolders(string query, int max, CancellationToken ct)
    {
        var list = new List<SearchResult>();
        var stop = DateTime.Now.AddMilliseconds(1500);
        var roots = new[]
        {
            Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.MyPictures,
            Environment.SpecialFolder.MyMusic, Environment.SpecialFolder.MyVideos,
        }.Select(Environment.GetFolderPath).Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"))
         .Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<(string Dir, int Depth)>(roots.Select(r => (r, 0)));
        var options = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = false, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System };
        while (queue.Count > 0 && list.Count < max && DateTime.Now < stop && !ct.IsCancellationRequested)
        {
            var (dir, depth) = queue.Dequeue();
            try
            {
                foreach (var entry in new DirectoryInfo(dir).EnumerateFileSystemInfos("*", options))
                {
                    bool folder = (entry.Attributes & FileAttributes.Directory) != 0;
                    if (folder && depth < 4 && entry.Name is not ("node_modules" or ".git" or "obj" or "bin" or "AppData")) queue.Enqueue((entry.FullName, depth + 1));
                    if (!entry.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)) continue;
                    list.Add(new SearchResult
                    {
                        Kind = folder ? ResultKind.Folder : ResultKind.File,
                        Title = entry.Name,
                        Subtitle = Path.GetDirectoryName(entry.FullName) ?? "",
                        Target = entry.FullName,
                        IconPath = entry.FullName,
                        Score = (folder ? 500 : 400) + (entry.Name.StartsWith(query, StringComparison.CurrentCultureIgnoreCase) ? 50 : 0),
                    });
                    if (list.Count >= max) break;
                }
            }
            catch (Exception) { }
        }
        return list;
    }

    // ---------------- Windows-Suchindex ----------------

    /// <summary>Fragt den Windows-Suchindex ab (ADO, in Windows enthalten – kein Zusatzpaket nötig).</summary>
    private static List<SearchResult> QueryIndex(string query, int max)
    {
        var list = new List<SearchResult>();
        var safe = query.Replace("'", "''").Replace("\"", "");
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile).Replace('\\', '/');
        var sql = $"SELECT TOP {max} System.ItemPathDisplay, System.ItemNameDisplay, System.ItemType, System.DateModified " +
                  $"FROM SystemIndex WHERE SCOPE='file:{home}' AND (System.ItemNameDisplay LIKE '{safe}%' OR CONTAINS(System.ItemNameDisplay, '\"{safe}*\"')) " +
                  "ORDER BY System.DateModified DESC";
        var connType = Type.GetTypeFromProgID("ADODB.Connection");
        if (connType is null) return list;
        dynamic conn = Activator.CreateInstance(connType)!;
        try
        {
            conn.ConnectionTimeout = 2;
            conn.CommandTimeout = 2;
            conn.Open("Provider=Search.CollatorDSO;Extended Properties='Application=Windows';");
            dynamic rs = conn.Execute(sql);
            while (!(bool)rs.EOF)
            {
                string path = rs.Fields.Item("System.ItemPathDisplay").Value?.ToString() ?? "";
                string name = rs.Fields.Item("System.ItemNameDisplay").Value?.ToString() ?? Path.GetFileName(path);
                string type = rs.Fields.Item("System.ItemType").Value?.ToString() ?? "";
                if (path.Length > 0 && !path.Contains(@"\AppData\", StringComparison.OrdinalIgnoreCase))
                {
                    bool folder = type.Equals("Directory", StringComparison.OrdinalIgnoreCase) || Directory.Exists(path);
                    list.Add(new SearchResult
                    {
                        Kind = folder ? ResultKind.Folder : ResultKind.File,
                        Title = name,
                        Subtitle = Path.GetDirectoryName(path) ?? "",
                        Target = path,
                        IconPath = path,
                        Score = folder ? 500 : 400,
                    });
                }
                rs.MoveNext();
            }
            rs.Close();
        }
        finally
        {
            try { conn.Close(); } catch { }
            System.Runtime.InteropServices.Marshal.ReleaseComObject(conn);
        }
        return list;
    }

    // ---------------- Aktionen & Einstellungen ----------------

    private static List<SearchResult>? _actions;

    private static List<SearchResult> Actions()
    {
        if (_actions is not null) return _actions;
        var app = (App)System.Windows.Application.Current;
        SearchResult A(string title, string sub, string glyph, Action run, string? key = null) =>
            new() { Kind = ResultKind.Action, Title = title, Subtitle = sub, Glyph = glyph, Run = run, Target = key ?? "action:" + title };
        SearchResult S(string title, string uri, string glyph = "") =>
            new() { Kind = ResultKind.Setting, Title = title, Subtitle = "Windows-Einstellungen", Glyph = glyph, Target = uri, Run = () => ShellActions.Launch(uri) };

        _actions =
        [
            A("GlassDesk-Einstellungen", "GlassDesk", "", app.OpenSettings),
            A("Neues Explore-26-Fenster", "Explore 26", "", () => Finder.FinderWindow.OpenNew()),
            A("Bildschirm sperren", "Aktion", "", ShellActions.Lock),
            A("Ruhezustand", "Aktion", "", ShellActions.Sleep),
            A("Neustart …", "Aktion", "", () => ShellActions.Power("restart")),
            A("Ausschalten …", "Aktion", "", () => ShellActions.Power("shutdown")),
            A("Abmelden …", "Aktion", "", () => ShellActions.Power("logoff")),
            A("Bildschirmfoto", "Aktion", "", () => ShellActions.Launch("ms-screenclip:")),
            A("Papierkorb öffnen", "Aktion", "", ShellActions.OpenRecycleBin),
            A("Kalender", "App", "\uE787", () => Windows.CalendarWindow.Open(null)),
            A("Aktivitätsanzeige (Task-Manager)", "Programm", "", () => ShellActions.Launch("taskmgr.exe")),
            A("GlassDesk-Wiederherstellung", "Alles zurücksetzen", "", app.OpenRecovery),
            S("WLAN", "ms-settings:network-wifi", ""),
            S("Bluetooth & Geräte", "ms-settings:bluetooth", ""),
            S("Bildschirm", "ms-settings:display", ""),
            S("Sound", "ms-settings:sound", ""),
            S("Benachrichtigungen", "ms-settings:notifications", ""),
            S("Energie & Akku", "ms-settings:powersleep", ""),
            S("Speicher", "ms-settings:storagesense", ""),
            S("Apps & Features", "ms-settings:appsfeatures", ""),
            S("Standard-Apps", "ms-settings:defaultapps", ""),
            S("Maus", "ms-settings:mousetouchpad", ""),
            S("Tastatur & Sprache", "ms-settings:regionlanguage", ""),
            S("Datum & Uhrzeit", "ms-settings:dateandtime", ""),
            S("Windows Update", "ms-settings:windowsupdate", ""),
            S("Konten", "ms-settings:yourinfo", ""),
            S("Datenschutz", "ms-settings:privacy", ""),
            S("Drucker & Scanner", "ms-settings:printers", ""),
            S("Info zu diesem PC", "ms-settings:about", ""),
        ];
        return _actions;
    }

    // ---------------- Rechner ----------------

    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");

    public static SearchResult? Calculate(string input)
    {
        var expr = input.Replace(" ", "");
        if (expr.Length < 3 || !expr.Any(char.IsDigit) || !expr.Any(c => "+-*/%^×÷:".Contains(c))) return null;
        if (expr.Any(c => !(char.IsDigit(c) || "+-*/().,%^×÷:".Contains(c)))) return null;
        try
        {
            expr = expr.Replace(',', '.').Replace('×', '*').Replace('÷', '/').Replace(':', '/');
            if (expr.Contains('^')) return null; // Potenzen kann DataTable nicht – lieber nichts als falsch
            var value = Convert.ToDouble(new DataTable().Compute(expr, null), CultureInfo.InvariantCulture);
            if (double.IsNaN(value) || double.IsInfinity(value)) return null;
            var text = Math.Abs(value) >= 1e15 ? value.ToString("E6", De) : Math.Round(value, 10).ToString("#,0.##########", De);
            return new SearchResult
            {
                Kind = ResultKind.Calculator,
                Title = $"= {text}",
                Subtitle = "Rechner – Eingabe kopiert das Ergebnis",
                Glyph = "",
                Score = 2000,
                Run = () => System.Windows.Clipboard.SetText(text),
            };
        }
        catch (Exception) { return null; }
    }

    // ---------------- Verlauf ----------------

    public static void Remember(SearchResult r)
    {
        if (string.IsNullOrEmpty(r.Target)) return;
        _history[r.Target] = _history.GetValueOrDefault(r.Target) + 1;
        try
        {
            Directory.CreateDirectory(AppPaths.RoamingDir);
            File.WriteAllText(HistoryFile, JsonSerializer.Serialize(_history));
        }
        catch (Exception ex) { Log.Warn("Spotlight-Verlauf nicht gespeichert", ex); }
    }

    private static Dictionary<string, int> LoadHistory()
    {
        try
        {
            var path = Path.Combine(AppPaths.RoamingDir, "spotlight-verlauf.json");
            if (File.Exists(path)) return JsonSerializer.Deserialize<Dictionary<string, int>>(File.ReadAllText(path)) ?? new();
        }
        catch (Exception) { }
        return new();
    }

    /// <summary>Zuletzt/oft benutzte Einträge für die leere Spotlight-Ansicht.</summary>
    public static IEnumerable<SearchResult> Favorites() =>
        _history.OrderByDescending(h => h.Value).Select(h => _apps.FirstOrDefault(a => a.Target == h.Key)).OfType<SearchResult>().Take(8);
}

