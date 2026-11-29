using System.Windows;
using System.Windows.Media.Animation;

namespace GlassDesk.Design.Theming;

public static class Motion
{
    private static bool _frameRateConfigured;

    /// <summary>Animationen dürfen ein- und ausgeschaltet werden (Einstellungen → Animationen).</summary>
    public static bool Enabled { get; set; } = true;

    /// <summary>WPF animiert standardmäßig mit 60 fps. Muss vor der ersten Animation aufgerufen werden.</summary>
    public static void ConfigureFrameRate(int fps)
    {
        if (_frameRateConfigured) return;
        try
        {
            Timeline.DesiredFrameRateProperty.OverrideMetadata(typeof(Timeline), new FrameworkPropertyMetadata { DefaultValue = fps });
            _frameRateConfigured = true;
        }
        catch (Exception)
        {
            // Bereits benutzt – dann bleibt es bei der WPF-Standardrate.
        }
    }

    public static Duration Fast => Enabled ? new Duration(TimeSpan.FromMilliseconds(120)) : new Duration(TimeSpan.Zero);
    public static Duration Normal => Enabled ? new Duration(TimeSpan.FromMilliseconds(200)) : new Duration(TimeSpan.Zero);
    public static Duration Slow => Enabled ? new Duration(TimeSpan.FromMilliseconds(320)) : new Duration(TimeSpan.Zero);
}

/// <summary>Zeichen aus "Segoe Fluent Icons" (in Windows 11 enthalten).</summary>
public static class Glyphs
{
    public const string Search = "";
    public const string Wifi = "";
    public const string Bluetooth = "";
    public const string Volume = "";
    public const string Brightness = "";
    public const string Moon = "";
    public const string Settings = "";
    public const string Folder = "";
    public const string Document = "";
    public const string Download = "";
    public const string Desktop = "";
    public const string Pictures = "";
    public const string Music = "";
    public const string Video = "";
    public const string Home = "";
    public const string Recent = "";
    public const string Cloud = "";
    public const string Trash = "";
    public const string Apps = "";
    public const string Check = "";
    public const string ChevronRight = "";
    public const string ChevronLeft = "";
    public const string ChevronDown = "";
    public const string Grid = "";
    public const string List = "";
    public const string Share = "";
    public const string Tag = "";
    public const string More = "";
    public const string Add = "";
    public const string Close = "";
    public const string Power = "";
    public const string Ethernet = "";
    public const string Calendar = "";
    public const string Clock = "";
    public const string Bell = "";
    public const string Camera = "";
    public const string Airplane = "";
    public const string Play = "";
    public const string Pause = "";
    public const string Previous = "";
    public const string Next = "";
    public const string Mic = "";
    public const string Lock = "";
    public const string Person = "";
    public const string Globe = "";
    public const string Mail = "";
    public const string Edit = "";
    public const string Copy = "";
    public const string Paste = "";
    public const string Info = "";
    public const string Palette = "";
    public const string Font = "";
    public const string Slider = "";
    public const string Mirror = "";
    public const string Share2 = "";
}
