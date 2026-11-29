namespace GlassDesk.Core;

/// <summary>Schlanker Datei-Logger. Fehler beim Loggen werden geschluckt, damit das Logging nie die App stört.</summary>
public static class Log
{
    private static readonly object Gate = new();

    public static void Info(string message) => Write("INFO", message, null);
    public static void Warn(string message, Exception? ex = null) => Write("WARN", message, ex);
    public static void Error(string message, Exception? ex = null) => Write("ERROR", message, ex);

    private static void Write(string level, string message, Exception? ex)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.LogDir);
            var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] [{AppPaths.ProcessTag}] {message}";
            if (ex is not null) line += Environment.NewLine + ex;
            var file = Path.Combine(AppPaths.LogDir, $"glassdesk-{DateTime.Now:yyyyMMdd}.log");
            lock (Gate) File.AppendAllText(file, line + Environment.NewLine);
        }
        catch
        {
            // Logging darf niemals einen Absturz auslösen.
        }
    }
}
