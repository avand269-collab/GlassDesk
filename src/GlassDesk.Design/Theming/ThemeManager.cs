using System.Windows;
using System.Windows.Media;
using GlassDesk.Core;
using Microsoft.Win32;
using ThemeMode = GlassDesk.Core.ThemeMode;

namespace GlassDesk.Design.Theming;

public sealed record AccentOption(string Name, string DisplayName, Color Dark, Color Light)
{
    public Color For(bool dark) => dark ? Dark : Light;
}

/// <summary>Die macOS-Akzentfarben.</summary>
public static class AccentPalette
{
    private static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    public static IReadOnlyList<AccentOption> All { get; } =
    [
        new("Blue", "Blau", C("#FF0A84FF"), C("#FF007AFF")),
        new("Purple", "Lila", C("#FFBF5AF2"), C("#FFAF52DE")),
        new("Pink", "Pink", C("#FFFF375F"), C("#FFFF2D55")),
        new("Red", "Rot", C("#FFFF453A"), C("#FFFF3B30")),
        new("Orange", "Orange", C("#FFFF9F0A"), C("#FFFF9500")),
        new("Yellow", "Gelb", C("#FFFFD60A"), C("#FFFFCC00")),
        new("Green", "Grün", C("#FF30D158"), C("#FF34C759")),
        new("Graphite", "Graphit", C("#FF8E8E93"), C("#FF8E8E93")),
    ];

    public static AccentOption Find(string name) =>
        All.FirstOrDefault(a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? All[0];
}

/// <summary>Schaltet hell/dunkel, Akzentfarbe, Material und Glas-Deckkraft zur Laufzeit um.
/// Alle Stile nutzen DynamicResource, daher aktualisiert sich die ganze Oberfläche sofort.</summary>
public static class ThemeManager
{
    private const string BaseUri = "pack://application:,,,/GlassDesk.Design;component/Themes/";
    private static ResourceDictionary? _current;
    private static bool _hooked;

    public static ThemeMode Mode { get; private set; } = ThemeMode.Dark;
    public static string AccentName { get; private set; } = "Blue";
    public static double TintFactor { get; private set; } = 1.0;
    public static GlassMaterial Material { get; private set; } = GlassMaterial.Blur;
    public static bool IsDark { get; private set; } = true;
    public static bool LiquidGlass { get; private set; } = true;
    public static double LiquidStrength { get; private set; } = 1.0;
    public static Color AccentColor { get; private set; }

    public static event EventHandler? Changed;

    public static void Initialize(AppearanceSettings a)
    {
        Mode = a.Theme;
        AccentName = a.Accent;
        TintFactor = a.TintFactor;
        Material = a.ReduceTransparency ? GlassMaterial.Solid : a.Material;
        LiquidGlass = a.LiquidGlass;
        LiquidStrength = Math.Clamp(a.LiquidStrength, 0.3, 1.5);
        if (!_hooked)
        {
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
            _hooked = true;
        }
        Apply();
    }

    public static void SetMode(ThemeMode mode) { Mode = mode; Apply(); }
    public static void SetAccent(string name) { AccentName = name; Apply(); }
    public static void SetTintFactor(double f) { TintFactor = Math.Clamp(f, 0.2, 2.0); Apply(); }
    public static void SetMaterial(GlassMaterial m) { Material = m; Apply(); }
    public static void SetLiquidGlass(bool on, double strength) { LiquidGlass = on; LiquidStrength = Math.Clamp(strength, 0.3, 1.5); Apply(); }

    public static bool SystemPrefersDark()
    {
        using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return k?.GetValue("AppsUseLightTheme") is int v && v == 0;
    }

    private static void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (Mode == ThemeMode.System && e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color)
            Application.Current?.Dispatcher.BeginInvoke(Apply);
    }

    public static void Apply()
    {
        var app = Application.Current;
        if (app is null) return;

        IsDark = Mode switch
        {
            ThemeMode.Light => false,
            ThemeMode.Dark => true,
            _ => SystemPrefersDark(),
        };

        var dict = new ResourceDictionary
        {
            Source = new Uri(BaseUri + (IsDark ? "Colors.Dark.xaml" : "Colors.Light.xaml"), UriKind.Absolute),
        };

        var accent = AccentPalette.Find(AccentName).For(IsDark);
        AccentColor = accent;
        dict["AccentColor"] = accent;
        dict["AccentBrush"] = Frozen(accent);
        dict["AccentHoverBrush"] = Frozen(Mix(accent, Colors.White, 0.12));
        dict["AccentPressedBrush"] = Frozen(Mix(accent, Colors.Black, 0.15));
        dict["FocusRingBrush"] = Frozen(WithAlpha(accent, 0x80));
        dict["SelectionBrush"] = Frozen(WithAlpha(accent, 0x66));

        bool solid = Material == GlassMaterial.Solid;
        dict["GlassTintBrush"] = Frozen(ScaleAlpha((Color)dict["GlassTintColor"], solid));
        dict["GlassStrongTintBrush"] = Frozen(ScaleAlpha((Color)dict["GlassStrongTintColor"], solid));

        var merged = app.Resources.MergedDictionaries;
        if (_current is not null) merged.Remove(_current);
        merged.Add(dict); // zuletzt hinzugefügte Wörterbücher werden zuerst durchsucht
        _current = dict;

        Changed?.Invoke(null, EventArgs.Empty);
    }

    private static Color ScaleAlpha(Color c, bool solid)
    {
        if (solid) return Color.FromArgb(0xFF, c.R, c.G, c.B);
        var a = (byte)Math.Clamp(Math.Round(c.A * TintFactor), 0, 255);
        return Color.FromArgb(a, c.R, c.G, c.B);
    }

    public static SolidColorBrush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    public static Color WithAlpha(Color c, byte a) => Color.FromArgb(a, c.R, c.G, c.B);

    public static Color Mix(Color a, Color b, double t) => Color.FromArgb(
        a.A,
        (byte)(a.R + (b.R - a.R) * t),
        (byte)(a.G + (b.G - a.G) * t),
        (byte)(a.B + (b.B - a.B) * t));
}
