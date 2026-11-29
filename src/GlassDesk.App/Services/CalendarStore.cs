using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Media;
using System.Windows.Threading;
using GlassDesk.App.Shell;
using GlassDesk.Core;

namespace GlassDesk.App.Services;

public enum CalendarRepeat { None, Daily, Weekly, Monthly, Yearly }

public sealed class CalendarEvent
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = "";
    public string Location { get; set; } = "";
    public string Notes { get; set; } = "";
    public DateTime Start { get; set; }
    public DateTime End { get; set; }
    public bool AllDay { get; set; }
    public string Calendar { get; set; } = "Privat";
    public CalendarRepeat Repeat { get; set; }
    /// <summary>Minuten vor Beginn, -1 = keine Erinnerung.</summary>
    public int ReminderMinutes { get; set; } = 10;
}

public sealed record CalendarOccurrence(CalendarEvent Event, DateTime Start, DateTime End);

/// <summary>Termine der Kalender-App. Liegen nur auf diesem PC in %AppData%\GlassDesk\kalender.json.</summary>
public static class CalendarStore
{
    private sealed class Data
    {
        public List<CalendarEvent> Events { get; set; } = new();
        public List<string> HiddenCalendars { get; set; } = new();
    }

    public static readonly (string Name, Color Color)[] Calendars =
    [
        ("Privat", Color.FromRgb(0x0A, 0x84, 0xFF)),
        ("Arbeit", Color.FromRgb(0xFF, 0x9F, 0x0A)),
        ("Familie", Color.FromRgb(0x30, 0xD1, 0x58)),
        ("Wichtig", Color.FromRgb(0xFF, 0x45, 0x3A)),
    ];

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
    private static Data? _data;

    /// <summary>Nur für Selbsttests: anderer Speicherort.</summary>
    public static string? FileOverride { get; set; }
    private static string FilePath => FileOverride ?? Path.Combine(AppPaths.RoamingDir, "kalender.json");

    public static event Action? Changed;

    private static Data Store
    {
        get
        {
            if (_data is not null) return _data;
            try { _data = File.Exists(FilePath) ? JsonSerializer.Deserialize<Data>(File.ReadAllText(FilePath), Options) : null; }
            catch (Exception ex)
            {
                Log.Error("Kalender konnte nicht gelesen werden", ex);
                try { SettingsStore.MoveToBackup(FilePath, "kalender-beschaedigt.json"); } catch (Exception e2) { Log.Warn("Kalender-Sicherung fehlgeschlagen", e2); }
            }
            return _data ??= new Data();
        }
    }

    public static void Reload() { _data = null; Changed?.Invoke(); }
    public static IReadOnlyList<CalendarEvent> Events => Store.Events;
    public static bool IsVisible(string calendar) => !Store.HiddenCalendars.Contains(calendar);

    public static void SetVisible(string calendar, bool visible)
    {
        Store.HiddenCalendars.Remove(calendar);
        if (!visible) Store.HiddenCalendars.Add(calendar);
        Save();
    }

    public static Color ColorOf(string calendar)
    {
        foreach (var c in Calendars) if (c.Name == calendar) return c.Color;
        return Calendars[0].Color;
    }

    public static void Upsert(CalendarEvent e)
    {
        if (e.End < e.Start) e.End = e.Start;
        Store.Events.RemoveAll(x => x.Id == e.Id);
        Store.Events.Add(e);
        Save();
    }

    public static void Remove(CalendarEvent e)
    {
        Store.Events.RemoveAll(x => x.Id == e.Id);
        Save();
    }

    private static void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(Store, Options));
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch (Exception ex) { Log.Error("Kalender konnte nicht gespeichert werden", ex); }
        Changed?.Invoke();
    }

    private static DateTime Step(DateTime start, CalendarRepeat repeat, int n) => repeat switch
    {
        CalendarRepeat.Daily => start.AddDays(n),
        CalendarRepeat.Weekly => start.AddDays(7 * n),
        CalendarRepeat.Monthly => start.AddMonths(n),
        CalendarRepeat.Yearly => start.AddYears(n),
        _ => start,
    };

    /// <summary>Alle sichtbaren Termine im Zeitraum, Wiederholungen ausgerechnet und sortiert.</summary>
    public static List<CalendarOccurrence> Between(DateTime from, DateTime to)
    {
        var list = new List<CalendarOccurrence>();
        foreach (var e in Store.Events)
        {
            if (!IsVisible(e.Calendar)) continue;
            var length = e.End - e.Start;
            if (e.Repeat == CalendarRepeat.None)
            {
                if (Overlaps(e.Start, e.End, e.AllDay, from, to)) list.Add(new(e, e.Start, e.End));
                continue;
            }
            for (int n = 0; n < 20000; n++)
            {
                var s = Step(e.Start, e.Repeat, n);
                if (s >= to) break;
                if (Overlaps(s, s + length, e.AllDay, from, to)) list.Add(new(e, s, s + length));
            }
        }
        list.Sort((a, b) => a.Event.AllDay != b.Event.AllDay ? (a.Event.AllDay ? -1 : 1) : a.Start.CompareTo(b.Start));
        return list;
    }

    private static bool Overlaps(DateTime start, DateTime end, bool allDay, DateTime from, DateTime to)
    {
        if (allDay) { start = start.Date; end = end.Date.AddDays(1); }
        return start < to && (end > from || (end == start && start >= from));
    }

    public static List<CalendarOccurrence> Upcoming(int count, int days = 60)
    {
        var now = DateTime.Now;
        return Between(now, now.AddDays(days)).Where(o => (o.Event.AllDay ? o.End.Date.AddDays(1) : o.End) > now)
            .OrderBy(o => o.Start).Take(count).ToList();
    }
}

/// <summary>Meldet fällige Termine. Ein einziger Zeitgeber wacht nur zum nächsten Termin auf.</summary>
public sealed class CalendarReminders : IDisposable
{
    private readonly DispatcherTimer _timer = new();
    private readonly HashSet<string> _done = new();
    public static event Action<CalendarOccurrence>? Due;

    public CalendarReminders()
    {
        _timer.Tick += (_, _) => Check();
        CalendarStore.Changed += Check;
        Check();
    }

    private void Check()
    {
        _timer.Stop();
        var now = DateTime.Now;
        DateTime? next = null;
        foreach (var o in CalendarStore.Between(now, now.AddHours(25)))
        {
            if (o.Event.ReminderMinutes < 0 || o.Event.AllDay) continue;
            var key = o.Event.Id + o.Start.Ticks;
            var at = o.Start.AddMinutes(-o.Event.ReminderMinutes);
            if (_done.Contains(key)) continue;
            if (at <= now)
            {
                _done.Add(key);
                NotificationStore.Add(o.Event.Title.Length > 0 ? o.Event.Title : "Termin", $"{o.Start:HH:mm} Uhr" + (o.Event.Location.Length > 0 ? " · " + o.Event.Location : ""));
                Due?.Invoke(o);
            }
            else if (next is null || at < next) next = at;
        }
        var wait = next is { } n ? n - now : TimeSpan.FromHours(1);
        _timer.Interval = wait < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : wait > TimeSpan.FromHours(1) ? TimeSpan.FromHours(1) : wait;
        _timer.Start();
    }

    public void Dispose()
    {
        _timer.Stop();
        CalendarStore.Changed -= Check;
    }
}
