namespace GlassDesk.App.Services;

/// <summary>Akkustand von Windows (nur lesen).</summary>
public static class PowerInfo
{
    public static bool HasBattery
    {
        get
        {
            try { return !System.Windows.Forms.SystemInformation.PowerStatus.BatteryChargeStatus.HasFlag(System.Windows.Forms.BatteryChargeStatus.NoSystemBattery); }
            catch (Exception) { return false; }
        }
    }

    /// <summary>Ladestand 0–1, ob das Netzteil steckt, und die Restlaufzeit (falls Windows sie kennt).</summary>
    public static (double level, bool charging, TimeSpan? remaining) Read()
    {
        var s = System.Windows.Forms.SystemInformation.PowerStatus;
        TimeSpan? left = s.BatteryLifeRemaining > 0 ? TimeSpan.FromSeconds(s.BatteryLifeRemaining) : null;
        return (Math.Clamp(s.BatteryLifePercent, 0, 1), s.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online, left);
    }

    /// <summary>Passendes Akku-Symbol aus Segoe Fluent Icons.</summary>
    public static string Glyph(double level, bool charging)
    {
        int step = (int)Math.Round(level * 10);
        if (step >= 10) return charging ? "\uE83E" : "\uE83F";
        return ((char)((charging ? 0xE85A : 0xE850) + Math.Max(0, step))).ToString();
    }
}
