using GlassDesk.App.Services;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GlassDesk.Core;
using GlassDesk.Design.Controls;
using GlassDesk.Design.Theming;
using ThemeMode = GlassDesk.Core.ThemeMode;

namespace GlassDesk.App.Windows;

public partial class GalleryWindow : GlassWindow
{
    private bool _ready;
    private GlassTestWindow? _glassTest;

    public GalleryWindow()
    {
        InitializeComponent();
        var a = App.Settings.Appearance;

        (a.Theme switch { Core.ThemeMode.Light => ThemeLight, Core.ThemeMode.System => ThemeSystem, _ => ThemeDark }).IsChecked = true;
        (a.Material switch
        {
            GlassMaterial.Acrylic => MatAcrylic,
            GlassMaterial.SystemAcrylic => MatAcrylic,
            GlassMaterial.Solid => MatSolid,
            _ => MatBlur,
        }).IsChecked = true;
        TintSlider.Value = a.TintFactor;

        BuildAccentDots();
        BuildCalendar();
        BuildClocks();
        BuildDock();
        BuildSwatches();
        ShowFontInfo();

        ThemeManager.Changed += OnThemeChanged;
        Closed += (_, _) => ThemeManager.Changed -= OnThemeChanged;
        Nav.SelectedIndex = 0;
        _ready = true;
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        BuildAccentDots();
        BuildSwatches();
    }

    // ---------- Darstellung ----------

    private void Theme_Checked(object sender, RoutedEventArgs e)
    {
        if (!_ready || sender is not RadioButton { Tag: string tag }) return;
        var mode = Enum.Parse<ThemeMode>(tag);
        App.Settings.Appearance.Theme = mode;
        ThemeManager.SetMode(mode);
        App.SaveSettings();
    }

    private void Material_Checked(object sender, RoutedEventArgs e)
    {
        if (!_ready || sender is not RadioButton { Tag: string tag }) return;
        var m = Enum.Parse<GlassMaterial>(tag);
        App.Settings.Appearance.Material = m;
        ThemeManager.SetMaterial(m);
        App.SaveSettings();
    }

    private void Tint_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_ready) return;
        App.Settings.Appearance.TintFactor = Math.Round(e.NewValue, 2);
        ThemeManager.SetTintFactor(e.NewValue);
        App.SaveSettings();
    }

    private void BuildAccentDots()
    {
        AccentHost.Children.Clear();
        foreach (var option in AccentPalette.All)
        {
            var dot = new RadioButton
            {
                Style = (Style)FindResource("AccentDot"),
                GroupName = "accent",
                Tag = ThemeManager.Frozen(option.For(ThemeManager.IsDark)),
                ToolTip = option.DisplayName,
                IsChecked = option.Name.Equals(ThemeManager.AccentName, StringComparison.OrdinalIgnoreCase),
            };
            var name = option.Name;
            dot.Checked += (_, _) =>
            {
                if (!_ready || name == ThemeManager.AccentName) return;
                App.Settings.Appearance.Accent = name;
                App.SaveSettings();
                // Erst nach dem Klick neu aufbauen, sonst wird der gerade geklickte Knopf entfernt.
                Dispatcher.BeginInvoke(() => ThemeManager.SetAccent(name));
            };
            AccentHost.Children.Add(dot);
        }
    }

    private void OpenGlassTest_Click(object sender, RoutedEventArgs e)
    {
        if (_glassTest is { IsLoaded: true }) { _glassTest.Activate(); return; }
        _glassTest = new GlassTestWindow { Owner = null };
        _glassTest.Closed += (_, _) => _glassTest = null;
        _glassTest.Show();
    }

    // ---------- Navigation ----------

    private void Nav_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || Nav.SelectedItem is not ListBoxItem { Tag: string target }) return;
        if (FindName(target) is FrameworkElement el)
        {
            var pos = el.TransformToVisual((Visual)Scroller.Content).Transform(new Point(0, 0));
            Scroller.ScrollToVerticalOffset(Math.Max(0, pos.Y - 4));
        }
    }

    private void Stage_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        Stage.Clip = new RectangleGeometry(new Rect(e.NewSize), 16, 16);
    }

    // ---------- Widgets ----------

    private void BuildCalendar()
    {
        var de = CultureInfo.GetCultureInfo("de-DE");
        var today = DateTime.Today;
        CalMonth.Text = Loc.T(today.ToString("MMMM", de).ToUpper(de));
        CalGrid.Children.Clear();

        foreach (var d in new[] { "M", "D", "M", "D", "F", "S", "S" })
            CalGrid.Children.Add(new TextBlock { Text = d, FontSize = 9, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Opacity = 0.6 });

        var first = new DateTime(today.Year, today.Month, 1);
        int offset = ((int)first.DayOfWeek + 6) % 7; // Montag zuerst
        for (int i = 0; i < offset; i++) CalGrid.Children.Add(new TextBlock());
        int days = DateTime.DaysInMonth(today.Year, today.Month);
        for (int day = 1; day <= days; day++)
        {
            var text = new TextBlock { Text = day.ToString(), FontSize = 9.5, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            if (day == today.Day)
            {
                text.Foreground = Brushes.White;
                text.FontWeight = FontWeights.Bold;
                CalGrid.Children.Add(new Grid
                {
                    Children =
                    {
                        new System.Windows.Shapes.Ellipse { Width = 15, Height = 15, Fill = (Brush)FindResource("CalendarRedBrush") },
                        text,
                    },
                });
            }
            else CalGrid.Children.Add(text);
        }
    }

    private void BuildClocks()
    {
        var zones = new (string City, string Id)[]
        {
            ("Berlin", "W. Europe Standard Time"),
            ("New York", "Eastern Standard Time"),
            ("Tokio", "Tokyo Standard Time"),
            ("Sydney", "AUS Eastern Standard Time"),
        };
        ClockGrid.Children.Clear();
        foreach (var (city, id) in zones)
        {
            DateTime time;
            try { time = TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTime.UtcNow, id); }
            catch (TimeZoneNotFoundException) { continue; }
            var diff = time - DateTime.Now;
            int hours = (int)Math.Round(diff.TotalHours);
            ClockGrid.Children.Add(new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                Children =
                {
                    new AnalogClock(time) { Width = 62, Height = 62 },
                    new TextBlock { Text = city, FontSize = 11, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) },
                    new TextBlock { Text = hours == 0 ? "Heute" : $"{(hours > 0 ? "+" : "")}{hours} Std.", FontSize = 10, Opacity = 0.65, HorizontalAlignment = HorizontalAlignment.Center },
                },
            });
        }
    }

    private void BuildDock()
    {
        var apps = new (string Glyph, string Name, string Top, string Bottom)[]
        {
            ("", "Explore 26", "#FF5AC8FA", "#FF1E6FE8"),
            ("", "Browser", "#FF64D2FF", "#FF0A60FF"),
            ("", "Mail", "#FF5EB4FF", "#FF1A5CF0"),
            ("", "Kalender", "#FFFFFFFF", "#FFE9E9EE"),
            ("", "Fotos", "#FFFFD27A", "#FFFF7A59"),
            ("", "Musik", "#FFFF6B81", "#FFFA2D48"),
            ("", "Systemeinstellungen", "#FF9A9AA2", "#FF5C5C66"),
        };
        DockHost.Children.Clear();
        foreach (var (glyph, name, top, bottom) in apps)
        {
            bool light = top == "#FFFFFFFF";
            var tile = new Border
            {
                Style = (Style)FindResource("AppIconTile"),
                Margin = new Thickness(4, 0, 4, 0),
                ToolTip = name,
                Background = new LinearGradientBrush((Color)ColorConverter.ConvertFromString(top), (Color)ColorConverter.ConvertFromString(bottom), 90),
                Child = new TextBlock
                {
                    Text = glyph,
                    FontFamily = (FontFamily)FindResource("SymbolFont"),
                    FontSize = 24,
                    Foreground = light ? (Brush)FindResource("CalendarRedBrush") : Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            };
            DockHost.Children.Add(tile);
        }
        DockHost.Children.Add(new Border { Width = 1, Margin = new Thickness(6, 6, 6, 6), Background = (Brush)FindResource("SeparatorBrush") });
        DockHost.Children.Add(new Border
        {
            Style = (Style)FindResource("AppIconTile"),
            Margin = new Thickness(4, 0, 4, 0),
            ToolTip = "Papierkorb",
            Background = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)),
            Child = new TextBlock { Text = "", FontFamily = (FontFamily)FindResource("SymbolFont"), FontSize = 24, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        });
    }

    private void BuildSwatches()
    {
        SwatchHost.Children.Clear();
        var keys = new[]
        {
            ("AccentBrush", "Akzent"), ("LabelPrimaryBrush", "Text"), ("LabelSecondaryBrush", "Text 2"),
            ("LabelTertiaryBrush", "Text 3"), ("SeparatorBrush", "Trennlinie"), ("WindowBackgroundBrush", "Fenster"),
            ("SidebarPanelBrush", "Seitenleiste"), ("GroupFillBrush", "Gruppe"), ("GlassTintBrush", "Glas"),
            ("GlassStrongTintBrush", "Glas stark"), ("DestructiveBrush", "Rot"), ("SuccessBrush", "Grün"), ("WarningBrush", "Orange"),
        };
        foreach (var (key, label) in keys)
        {
            SwatchHost.Children.Add(new StackPanel
            {
                Width = 86,
                Margin = new Thickness(0, 0, 10, 12),
                Children =
                {
                    new Border { Height = 40, CornerRadius = new CornerRadius(10), Background = (Brush)FindResource(key), BorderBrush = (Brush)FindResource("SeparatorBrush"), BorderThickness = new Thickness(1) },
                    new TextBlock { Text = label, FontSize = 11, Margin = new Thickness(2, 5, 0, 0) },
                },
            });
        }
    }

    private void ShowFontInfo()
    {
        var family = (FontFamily)FindResource("SystemFont");
        var installed = Fonts.SystemFontFamilies.Select(f => f.Source).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var used = family.Source.Split(',').Select(s => s.Trim()).FirstOrDefault(installed.Contains) ?? "Standard";
        FontInfo.Text = $"Aktive Systemschrift: {used}" + (used.StartsWith("SF", StringComparison.OrdinalIgnoreCase)
            ? ""
            : "  ·  SF Pro wird automatisch verwendet, sobald es installiert ist.");
    }
}

/// <summary>Kleine Analoguhr für das Weltuhren-Widget (Zeiger laufen live).</summary>
public sealed class AnalogClock : FrameworkElement
{
    private readonly TimeSpan _offset;
    private readonly System.Windows.Threading.DispatcherTimer _timer;

    public AnalogClock(DateTime zoneTime)
    {
        _offset = zoneTime - DateTime.Now;
        _timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) => InvalidateVisual();
        Loaded += (_, _) => _timer.Start();
        Unloaded += (_, _) => _timer.Stop();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var now = DateTime.Now + _offset;
        bool day = now.Hour is >= 7 and < 19;
        double r = Math.Min(ActualWidth, ActualHeight) / 2;
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        var face = day ? Brushes.White : new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1E));
        var ink = day ? Brushes.Black : Brushes.White;
        dc.DrawEllipse(face, null, c, r, r);

        for (int i = 1; i <= 12; i++)
        {
            double a = i * Math.PI / 6;
            var p = new Point(c.X + Math.Sin(a) * r * 0.78, c.Y - Math.Cos(a) * r * 0.78);
            var ft = new FormattedText(i.ToString(), CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI Variable Text"), r * 0.2, ink, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.DrawText(ft, new Point(p.X - ft.Width / 2, p.Y - ft.Height / 2));
        }

        void Hand(double angle, double length, double width, Brush brush)
        {
            var pen = new Pen(brush, width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            dc.DrawLine(pen, c, new Point(c.X + Math.Sin(angle) * length, c.Y - Math.Cos(angle) * length));
        }

        Hand((now.Hour % 12 + now.Minute / 60.0) * Math.PI / 6, r * 0.48, 2.4, ink);
        Hand((now.Minute + now.Second / 60.0) * Math.PI / 30, r * 0.7, 1.8, ink);
        Hand(now.Second * Math.PI / 30, r * 0.76, 0.9, new SolidColorBrush(Color.FromRgb(0xFF, 0x95, 0x00)));
        dc.DrawEllipse(ink, null, c, 1.8, 1.8);
    }
}
