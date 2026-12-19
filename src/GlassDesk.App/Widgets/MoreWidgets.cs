using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using GlassDesk.App.Services;
using GlassDesk.Design.Controls;

namespace GlassDesk.App.Widgets;

/// <summary>Wetter wie das macOS-Widget: Ort, Temperatur, Zustand, Höchst/Tiefst und 6 Stunden.</summary>
public sealed class WeatherWidget : GlassPanel
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMinutes(15) };

    public WeatherWidget()
    {
        Width = 344; Height = 166;
        CornerRadius = new CornerRadius(22);
        Padding = new Thickness(16, 12, 16, 12);
        Tag = "tile";
        _timer.Tick += async (_, _) => await LoadAsync();
        Loaded += async (_, _) => { _timer.Start(); await LoadAsync(); };
        Unloaded += (_, _) => _timer.Stop();
    }

    private async Task LoadAsync()
    {
        if (!WeatherService.IsConfigured)
        {
            Content = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new TextBlock { Text = "🌤️  Wetter", FontSize = 15, FontWeight = FontWeights.SemiBold },
                    new TextBlock { Text = "Wähle in den Systemeinstellungen unter „Widgets“ deinen Ort.", TextWrapping = TextWrapping.Wrap, Opacity = 0.7, Margin = new Thickness(0, 6, 0, 0) },
                },
            };
            return;
        }
        var w = await WeatherService.GetAsync();
        if (w is null)
        {
            Content = new TextBlock { Text = "Wetter derzeit nicht verfügbar (keine Verbindung?)", TextWrapping = TextWrapping.Wrap, Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center };
            return;
        }
        var (emoji, text) = WeatherService.Describe(w.Code, DateTime.Now.Hour is < 7 or >= 19);
        var top = new DockPanel();
        var right = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right };
        right.Children.Add(new TextBlock { Text = emoji, FontFamily = new FontFamily("Segoe UI Emoji"), FontSize = 18, HorizontalAlignment = HorizontalAlignment.Right });
        right.Children.Add(new TextBlock { Text = text, FontSize = 11, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Right });
        right.Children.Add(new TextBlock { Text = $"H:{w.Max:0}° T:{w.Min:0}°", FontSize = 11, HorizontalAlignment = HorizontalAlignment.Right });
        DockPanel.SetDock(right, Dock.Right);
        top.Children.Add(right);
        top.Children.Add(new StackPanel
        {
            Children =
            {
                new TextBlock { Text = w.City.Split(',')[0], FontSize = 13, FontWeight = FontWeights.SemiBold },
                new TextBlock { Text = $"{w.Temperature:0}°", FontSize = 34, FontWeight = FontWeights.Light, Margin = new Thickness(0, -4, 0, 0) },
            },
        });
        var hours = new UniformGrid { Columns = 6, Margin = new Thickness(0, 6, 0, 0) };
        foreach (var h in w.Hours)
        {
            var (e, _) = WeatherService.Describe(h.Code, h.Time.Hour is < 7 or >= 19);
            hours.Children.Add(new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                Children =
                {
                    new TextBlock { Text = h.Time.ToString("HH", CultureInfo.InvariantCulture) + " Uhr", FontSize = 10, Opacity = 0.7, HorizontalAlignment = HorizontalAlignment.Center },
                    new TextBlock { Text = e, FontFamily = new FontFamily("Segoe UI Emoji"), FontSize = 14, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 2) },
                    new TextBlock { Text = $"{h.Temperature:0}°", FontSize = 11, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center },
                },
            });
        }
        Content = new StackPanel { Children = { top, hours } };
    }
}

/// <summary>"Jetzt läuft" – Titel, Interpret, Cover und Steuerung.</summary>
public sealed class NowPlayingWidget : GlassPanel
{
    private readonly Image _art = new() { Width = 64, Height = 64, Stretch = Stretch.UniformToFill };
    private readonly TextBlock _title = new() { FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, Text = "Nichts wird abgespielt" };
    private readonly TextBlock _artist = new() { Opacity = 0.7, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _play = new() { Text = "", FontFamily = new FontFamily("Segoe Fluent Icons"), FontSize = 20 };

    public NowPlayingWidget()
    {
        Width = 344; Height = 96;
        CornerRadius = new CornerRadius(22);
        Padding = new Thickness(14, 12, 16, 12);
        Tag = "tile";
        Button B(TextBlock content, Func<Task<bool>> action)
        {
            var b = new Button { Content = content, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(6), MinWidth = 0, Focusable = false, Template = PlainTemplate() };
            b.Click += async (_, _) => await action();
            return b;
        }
        var controls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        controls.Children.Add(B(new TextBlock { Text = "", FontFamily = new FontFamily("Segoe Fluent Icons"), FontSize = 14 }, MediaHub.PreviousAsync));
        controls.Children.Add(B(_play, MediaHub.PlayPauseAsync));
        controls.Children.Add(B(new TextBlock { Text = "", FontFamily = new FontFamily("Segoe Fluent Icons"), FontSize = 14 }, MediaHub.NextAsync));
        DockPanel.SetDock(controls, Dock.Right);
        var artBox = new Border { Width = 64, Height = 64, CornerRadius = new CornerRadius(10), ClipToBounds = true, Child = _art, Margin = new Thickness(0, 0, 12, 0) };
        artBox.SetResourceReference(Border.BackgroundProperty, "TileOffFillBrush");
        DockPanel.SetDock(artBox, Dock.Left);
        Content = new DockPanel { Children = { artBox, controls, new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _title, _artist } } } };
        void Show()
        {
            var info = MediaHub.Current;
            _title.Text = Loc.T(info is null || string.IsNullOrWhiteSpace(info.Title) ? "Nichts wird abgespielt" : info.Title);
            _artist.Text = Loc.T(info is null ? "" : string.IsNullOrWhiteSpace(info.Artist) ? info.App : info.Artist);
            _art.Source = info?.Artwork;
            _play.Text = Loc.T(info?.IsPlaying == true ? "" : "");
        }
        Loaded += (_, _) => { MediaHub.Acquire(); MediaHub.Changed += Show; Show(); };
        Unloaded += (_, _) => { MediaHub.Changed -= Show; MediaHub.Release(); };
    }

    private static ControlTemplate PlainTemplate()
    {
        var t = new ControlTemplate(typeof(Button));
        var bd = new FrameworkElementFactory(typeof(Border));
        bd.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        bd.SetValue(Border.PaddingProperty, new Thickness(6));
        bd.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        t.VisualTree = bd;
        return t;
    }
}

/// <summary>Systemauslastung: CPU, Arbeitsspeicher, Laufwerk C:.</summary>
public sealed class SystemWidget : GlassPanel
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly (Border bar, TextBlock value)[] _rows;

    public SystemWidget()
    {
        Width = 344; Height = 112;
        CornerRadius = new CornerRadius(22);
        Padding = new Thickness(16, 12, 16, 12);
        Tag = "tile";
        var stack = new StackPanel();
        _rows = new[] { "CPU", "Arbeitsspeicher", "Laufwerk C:" }.Select(label =>
        {
            var bar = new Border { Height = 6, CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
            bar.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
            var track = new Border { Height = 6, CornerRadius = new CornerRadius(3), Child = bar, Margin = new Thickness(0, 3, 0, 7) };
            track.SetResourceReference(Border.BackgroundProperty, "SliderTrackBrush");
            var value = new TextBlock { FontSize = 11, Opacity = 0.7 };
            DockPanel.SetDock(value, Dock.Right);
            stack.Children.Add(new DockPanel { Children = { value, new TextBlock { Text = label, FontSize = 11, FontWeight = FontWeights.SemiBold } } });
            stack.Children.Add(track);
            return (bar, value);
        }).ToArray();
        Content = stack;
        _timer.Tick += (_, _) => Update();
        Loaded += (_, _) => { SystemInfo.Cpu(); Update(); _timer.Start(); };
        Unloaded += (_, _) => _timer.Stop();
    }

    private void Update()
    {
        double width = ActualWidth - Padding.Left - Padding.Right;
        void Set(int i, double fraction, string text) { _rows[i].bar.Width = Math.Max(0, width * Math.Clamp(fraction, 0, 1)); _rows[i].value.Text = text; }
        var cpu = SystemInfo.Cpu();
        Set(0, cpu, $"{cpu:P0}");
        var (used, total) = SystemInfo.Memory();
        Set(1, used, $"{used * total:0.0} von {total:0} GB");
        try
        {
            var c = new DriveInfo("C");
            double usedC = 1 - (double)c.AvailableFreeSpace / c.TotalSize;
            Set(2, usedC, $"{c.AvailableFreeSpace / 1e9:0} GB frei");
        }
        catch (Exception) { Set(2, 0, "–"); }
    }
}
