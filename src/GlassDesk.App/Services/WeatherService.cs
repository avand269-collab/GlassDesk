using System.Globalization;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using GlassDesk.Core;

namespace GlassDesk.App.Services;

public sealed record HourForecast(DateTime Time, double Temperature, int Code);
public sealed record WeatherNow(string City, double Temperature, int Code, double Max, double Min, IReadOnlyList<HourForecast> Hours, DateTime FetchedAt);

/// <summary>
/// Wetter über Open-Meteo (kostenlos, kein Konto, kein Schlüssel). Es wird nur abgefragt,
/// wenn in den Einstellungen ein Ort gewählt ist. Ergebnis wird 15 Minuten zwischengespeichert.
/// </summary>
public static class WeatherService
{
    private static readonly HttpClient Http = CreateClient();
    private static WeatherNow? _cache;

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("GlassDesk/0.1");
        return c;
    }

    public static bool IsConfigured => App.Settings.Widgets.WeatherLatitude is not null && App.Settings.Widgets.WeatherLongitude is not null;

    public static async Task<(double lat, double lon, string name)?> GeocodeAsync(string city)
    {
        var url = $"https://geocoding-api.open-meteo.com/v1/search?name={Uri.EscapeDataString(city)}&count=1&language=de&format=json";
        using var doc = JsonDocument.Parse(await Http.GetStringAsync(url));
        if (!doc.RootElement.TryGetProperty("results", out var results) || results.GetArrayLength() == 0) return null;
        var r = results[0];
        var name = r.GetProperty("name").GetString() ?? city;
        if (r.TryGetProperty("country", out var country)) name += ", " + country.GetString();
        return (r.GetProperty("latitude").GetDouble(), r.GetProperty("longitude").GetDouble(), name);
    }

    public static void Invalidate() => _cache = null;

    public static async Task<WeatherNow?> GetAsync()
    {
        var w = App.Settings.Widgets;
        if (w.WeatherLatitude is not double lat || w.WeatherLongitude is not double lon) return null;
        if (_cache is not null && (DateTime.Now - _cache.FetchedAt).TotalMinutes < 15) return _cache;
        try
        {
            var inv = CultureInfo.InvariantCulture;
            var url = $"https://api.open-meteo.com/v1/forecast?latitude={lat.ToString(inv)}&longitude={lon.ToString(inv)}" +
                      "&current=temperature_2m,weather_code&hourly=temperature_2m,weather_code" +
                      "&daily=temperature_2m_max,temperature_2m_min&timezone=auto&forecast_days=2";
            using var doc = JsonDocument.Parse(await Http.GetStringAsync(url));
            var root = doc.RootElement;
            var cur = root.GetProperty("current");
            var daily = root.GetProperty("daily");
            var hourly = root.GetProperty("hourly");
            var times = hourly.GetProperty("time").EnumerateArray().Select(t => DateTime.Parse(t.GetString()!, inv)).ToList();
            var temps = hourly.GetProperty("temperature_2m").EnumerateArray().Select(t => t.GetDouble()).ToList();
            var codes = hourly.GetProperty("weather_code").EnumerateArray().Select(t => t.GetInt32()).ToList();
            var now = DateTime.Now;
            var hours = times.Select((t, i) => new HourForecast(t, temps[i], codes[i])).Where(h => h.Time > now.AddMinutes(-30)).Take(6).ToList();
            _cache = new WeatherNow(w.WeatherCity ?? "", cur.GetProperty("temperature_2m").GetDouble(), cur.GetProperty("weather_code").GetInt32(),
                daily.GetProperty("temperature_2m_max")[0].GetDouble(), daily.GetProperty("temperature_2m_min")[0].GetDouble(), hours, DateTime.Now);
            return _cache;
        }
        catch (Exception ex)
        {
            Log.Warn("Wetter konnte nicht geladen werden", ex);
            return _cache; // lieber alte Daten als gar keine (mit Zeitstempel sichtbar)
        }
    }

    /// <summary>WMO-Wettercode → Symbol und deutsche Beschreibung.</summary>
    public static (string Emoji, string Text) Describe(int code, bool night = false) => code switch
    {
        0 => (night ? "🌙" : "☀️", "Klar"),
        1 => (night ? "🌙" : "🌤️", "Überwiegend klar"),
        2 => ("⛅", "Teilweise bewölkt"),
        3 => ("☁️", "Bedeckt"),
        45 or 48 => ("🌫️", "Nebel"),
        51 or 53 or 55 or 56 or 57 => ("🌦️", "Nieselregen"),
        61 or 63 or 65 or 66 or 67 => ("🌧️", "Regen"),
        71 or 73 or 75 or 77 => ("🌨️", "Schnee"),
        80 or 81 or 82 => ("🌦️", "Regenschauer"),
        85 or 86 => ("🌨️", "Schneeschauer"),
        95 or 96 or 99 => ("⛈️", "Gewitter"),
        _ => ("🌡️", "Wetter"),
    };
}

/// <summary>CPU-, Arbeitsspeicher- und Laufwerksauslastung (nur abgefragt, solange sichtbar).</summary>
public static class SystemInfo
{
    [StructLayout(LayoutKind.Sequential)] private struct FILETIME { public uint Low, High; public ulong Value => ((ulong)High << 32) | Low; }
    [DllImport("kernel32.dll")] private static extern bool GetSystemTimes(out FILETIME idle, out FILETIME kernel, out FILETIME user);

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX { public uint dwLength, dwMemoryLoad; public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual; }
    [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);

    private static ulong _lastIdle, _lastTotal;

    /// <summary>CPU-Auslastung seit dem letzten Aufruf (0..1).</summary>
    public static double Cpu()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user)) return 0;
        ulong total = kernel.Value + user.Value;
        double result = _lastTotal == 0 ? 0 : 1.0 - (double)(idle.Value - _lastIdle) / Math.Max(1, total - _lastTotal);
        _lastIdle = idle.Value; _lastTotal = total;
        return Math.Clamp(result, 0, 1);
    }

    public static (double used, double totalGb) Memory()
    {
        var m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (!GlobalMemoryStatusEx(ref m)) return (0, 0);
        return (1 - (double)m.ullAvailPhys / m.ullTotalPhys, m.ullTotalPhys / 1e9);
    }
}
