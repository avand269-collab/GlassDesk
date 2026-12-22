using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GlassDesk.App.Services;
using GlassDesk.Core;
using GlassDesk.Design.Controls;

namespace GlassDesk.App.Windows;

/// <summary>
/// Quick Look: Datei markieren, Leertaste drücken – Vorschau für Bilder, Videos, PDFs und Texte.
/// Leertaste oder Esc schließt, Pfeiltasten blättern durch die Dateien im Ordner.
/// </summary>
public sealed class QuickLookWindow : GlassWindow
{
    private static readonly string[] ImageExt = [".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp", ".tif", ".tiff", ".ico", ".heic", ".jfif"];
    private static readonly string[] VideoExt = [".mp4", ".mov", ".m4v", ".wmv", ".avi", ".mkv", ".mp3", ".wav", ".m4a", ".wma", ".aac", ".flac", ".ogg", ".opus", ".webm", ".3gp"];
    private static readonly string[] TextExt = [".txt", ".md", ".log", ".json", ".xml", ".csv", ".ini", ".cfg", ".yaml", ".yml", ".cs", ".js", ".ts", ".py", ".html", ".css", ".ps1", ".bat", ".cmd", ".xaml", ".csproj", ".sln", ".c", ".cpp", ".h", ".java", ".lua", ".sql"];

    private static QuickLookWindow? _open;

    private readonly IReadOnlyList<string> _files;
    private int _index;
    private readonly TextBlock _name = new() { FontSize = 13, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Border _stage = new() { ClipToBounds = true };
    private MediaElement? _media;
    private int _loadId;
    private readonly TextBlock _count = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 4, 0) };
    private readonly Button _prev, _next, _rotate, _zoomIn, _zoomOut;
    private MediaPlayerState? _player;
    private Image? _picture;
    private ScrollViewer? _pictureView;
    private double _zoom = 1;
    private int _angle;
    /// <summary>Wiederholen und Lautstärke gelten auch für die nächste Datei.</summary>
    private static bool _loop;
    private static double _volume = 0.8;

    /// <summary>Zustand der laufenden Wiedergabe – Knöpfe, Tasten und Zeitleiste arbeiten alle damit.</summary>
    private sealed class MediaPlayerState(MediaElement media)
    {
        public bool Playing { get; private set; } = true;
        public Action? Changed;
        public void Play() { media.Play(); Playing = true; Changed?.Invoke(); }
        public void Pause() { media.Pause(); Playing = false; Changed?.Invoke(); }
        public void Toggle() { if (Playing) Pause(); else Play(); }
        public void Skip(double seconds)
        {
            if (!media.NaturalDuration.HasTimeSpan) return;
            var to = media.Position + TimeSpan.FromSeconds(seconds);
            media.Position = to < TimeSpan.Zero ? TimeSpan.Zero : to > media.NaturalDuration.TimeSpan ? media.NaturalDuration.TimeSpan : to;
            Changed?.Invoke();
        }
        public void Ended()
        {
            media.Position = TimeSpan.Zero;
            if (_loop) Play(); else Pause();
        }
    }

    private QuickLookWindow(IReadOnlyList<string> files, int index)
    {
        _files = files;
        _index = index;
        ShowInSwitcher = false;
        Width = 820;
        Height = 600;
        MinWidth = 360;
        MinHeight = 260;
        TitleBarHeight = 44;
        WindowCornerRadius = new CornerRadius(18);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Topmost = true;

        var open = new Button { Content = "Öffnen", Height = 26, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(8, 0, 0, 0) };
        open.SetResourceReference(StyleProperty, "PushButton");
        open.Click += (_, _) => { ShellActions.OpenFile(_files[_index]); Close(); };
        WindowChromeHelper(open);

        // Mac-Fensterknöpfe: Schließen, Minimieren, Vollbild
        var lights = new GlassDesk.Design.Controls.TrafficLights { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
        var bar = new DockPanel { Height = 44, Margin = new Thickness(22, 0, 12, 0), LastChildFill = true };
        DockPanel.SetDock(lights, Dock.Left);
        DockPanel.SetDock(open, Dock.Right);
        bar.Children.Add(lights);
        bar.Children.Add(open);
        Button Tool(string glyph, string tip, Action click)
        {
            var b = new Button { Content = glyph, ToolTip = tip, VerticalAlignment = VerticalAlignment.Center, Focusable = false };
            b.SetResourceReference(StyleProperty, "ToolbarButton");
            b.Click += (_, _) => click();
            WindowChromeHelper(b);
            return b;
        }
        _prev = Tool("\uE76B", "Vorherige Datei (←)", () => Step(-1));
        _next = Tool("\uE76C", "Nächste Datei (→)", () => Step(1));
        _rotate = Tool("\uE7AD", "Drehen (R)", Rotate);
        _zoomOut = Tool("\uE71F", "Verkleinern (−)", () => Zoom(1 / 1.25));
        _zoomIn = Tool("\uE8A3", "Vergrößern (+)", () => Zoom(1.25));
        var with = Tool("\uE7AC", "Öffnen mit …", () => Finder.FileOps.OpenWith(_files[_index]));
        _count.SetResourceReference(TextBlock.ForegroundProperty, "LabelSecondaryBrush");
        var tools = new StackPanel { Orientation = Orientation.Horizontal, Children = { _zoomOut, _zoomIn, _rotate, _prev, _count, _next, with } };
        DockPanel.SetDock(tools, Dock.Right);
        bar.Children.Add(tools);
        bar.Children.Add(_name);

        var root = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        root.Children.Add(bar);
        root.Children.Add(_stage);
        Content = root;

        PreviewKeyDown += OnKey;
        _stage.Background = Brushes.Transparent;
        _stage.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2) { ToggleFull(); e.Handled = true; } };
        _stage.PreviewMouseWheel += (_, e) => { if (_picture is not null && Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) { Zoom(e.Delta > 0 ? 1.15 : 1 / 1.15); e.Handled = true; } };
        _stage.SizeChanged += (_, _) => FitPicture();
        Closed += (_, _) => { StopMedia(); if (_open == this) _open = null; };
        Show(_index);
    }

    /// <summary>Öffnet Quick Look oder schließt es, falls es schon offen ist (wie die Leertaste am Mac).</summary>
    public static void Toggle(IReadOnlyList<string> files, int index, Window? owner)
    {
        if (_open is { } w)
        {
            // Minimiert: Leertaste holt die Vorschau zurück statt sie zu schließen
            if (w.WindowState == WindowState.Minimized) { w.WindowState = WindowState.Normal; w.Activate(); }
            else w.Close();
            return;
        }
        if (files.Count == 0 || index < 0 || index >= files.Count) return;
        _open = new QuickLookWindow(files, index);
        if (owner is { IsVisible: true }) _open.Owner = owner;
        _open.Show();
        _open.Activate();
    }

    public static bool IsOpen => _open is not null;

    private static void WindowChromeHelper(IInputElement e) => System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(e, true);

    private void OnKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Space or Key.Escape: Close(); break;
            case Key.Left or Key.Up: Step(-1); break;
            case Key.Right or Key.Down: Step(1); break;
            case Key.F11 or Key.F: ToggleFull(); break;
            case Key.R when _picture is not null: Rotate(); break;
            case Key.OemPlus or Key.Add when _picture is not null: Zoom(1.25); break;
            case Key.OemMinus or Key.Subtract when _picture is not null: Zoom(1 / 1.25); break;
            case Key.D0 or Key.NumPad0 when _picture is not null: _zoom = 1; FitPicture(); break;
            case Key.K when _player is not null: _player.Toggle(); break;
            case Key.J when _player is not null: _player.Skip(-10); break;
            case Key.L when _player is not null: _player.Skip(10); break;
            case Key.Enter: ShellActions.OpenFile(_files[_index]); Close(); break;
            default: return;
        }
        e.Handled = true;
    }

    private static readonly string[] AudioExt = [".mp3", ".wav", ".m4a", ".wma", ".aac", ".flac", ".ogg", ".opus"];
    private System.Windows.Threading.DispatcherTimer? _mediaTimer;

    private void Step(int by)
    {
        int to = _index + by;
        if (to >= 0 && to < _files.Count) Show(to);
    }

    private void ToggleFull() => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void Rotate() { _angle = (_angle + 90) % 360; FitPicture(); }

    private void Zoom(double factor)
    {
        _zoom = Math.Clamp(_zoom * factor, 0.25, 8);
        if (Math.Abs(_zoom - 1) < 0.03) _zoom = 1;
        FitPicture();
    }

    /// <summary>Bei Zoom 1 passt das Bild genau ins Fenster, auch gedreht; darüber hinaus lässt es sich verschieben.</summary>
    private void FitPicture()
    {
        if (_picture is null || _pictureView is null) return;
        double w = Math.Max(40, _stage.ActualWidth - 26), h = Math.Max(40, _stage.ActualHeight - 16);
        bool side = _angle % 180 != 0;
        _picture.MaxWidth = side ? h : w;
        _picture.MaxHeight = side ? w : h;
        _picture.LayoutTransform = new TransformGroup { Children = { new RotateTransform(_angle), new ScaleTransform(_zoom, _zoom) } };
    }

    private void StopMedia()
    {
        _player = null;
        _mediaTimer?.Stop();
        _mediaTimer = null;
        if (_media is null) return;
        try { _media.Stop(); _media.Close(); } catch (Exception) { }
        _media = null;
    }

    private async void Show(int index)
    {
        _index = index;
        int id = ++_loadId;
        StopMedia();
        var path = _files[index];
        var ext = Path.GetExtension(path).ToLowerInvariant();
        _name.Text = Path.GetFileName(path.TrimEnd('\\'));
        Title = _name.Text;
        _stage.Child = null;
        _picture = null; _pictureView = null; _zoom = 1; _angle = 0;
        _count.Text = _files.Count > 1 ? $"{index + 1} / {_files.Count}" : "";
        _prev.IsEnabled = index > 0;
        _next.IsEnabled = index < _files.Count - 1;
        _prev.Visibility = _next.Visibility = _files.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        _rotate.Visibility = _zoomIn.Visibility = _zoomOut.Visibility = Visibility.Collapsed;

        try
        {
            if (ImageExt.Contains(ext) && await IconService.GetThumbnail(path, 1600) is { } img)
            {
                if (id != _loadId) return;
                _picture = new Image { Source = img, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                RenderOptions.SetBitmapScalingMode(_picture, BitmapScalingMode.HighQuality);
                _pictureView = new ScrollViewer { Content = _picture, Focusable = false, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.Both, Margin = new Thickness(12, 0, 12, 12) };
                _stage.Child = _pictureView;
                _rotate.Visibility = _zoomIn.Visibility = _zoomOut.Visibility = Visibility.Visible;
                FitPicture();
                return;
            }
            if (VideoExt.Contains(ext))
            {
                bool audio = AudioExt.Contains(ext);
                _media = new MediaElement { Source = new Uri(path), LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Close, Stretch = Stretch.Uniform, Volume = _volume };
                _media.MediaFailed += async (_, e) =>
                {
                    Log.Warn($"Vorschau nicht abspielbar: {path}", e.ErrorException);
                    if (id != _loadId) return;
                    StopMedia();
                    var card = await InfoCard(path, "Windows kann dieses Format nicht abspielen. „Öffnen“ startet das passende Programm.");
                    if (id == _loadId) _stage.Child = card;
                };
                var top = audio ? await AudioCard(path, _media) : (FrameworkElement)_media;
                if (id != _loadId) return;
                var player = new DockPanel { Margin = new Thickness(12, 0, 12, 12) };
                var controls = MediaControls(_media);
                DockPanel.SetDock(controls, Dock.Bottom);
                player.Children.Add(controls);
                player.Children.Add(top);
                _stage.Child = player;
                _media.Play();
                return;
            }
            if (ext == ".pdf" && await RenderPdf(path) is { Pages.Count: > 0 } pdf)
            {
                if (id != _loadId) return;
                var (pages, more) = pdf;
                var stack = new StackPanel { Margin = new Thickness(12, 0, 12, 12) };
                foreach (var p in pages) stack.Children.Add(new Border { Margin = new Thickness(0, 0, 0, 10), Background = Brushes.White, Child = new Image { Source = p, Stretch = Stretch.Uniform } });
                if (more > 0)
                {
                    var rest = new TextBlock { Text = $"… {more} weitere Seiten – „Öffnen“ zeigt das ganze Dokument.", HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 10) };
                    rest.SetResourceReference(TextBlock.ForegroundProperty, "LabelSecondaryBrush");
                    stack.Children.Add(rest);
                }
                _stage.Child = new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
                return;
            }
            if (TextExt.Contains(ext) && File.Exists(path))
            {
                var text = await Task.Run(() => ReadStart(path));
                if (id != _loadId) return;
                var box = new TextBox
                {
                    Text = text, IsReadOnly = true, BorderThickness = new Thickness(0), Background = Brushes.Transparent,
                    FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 12.5, Padding = new Thickness(16, 4, 16, 16),
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                };
                box.SetResourceReference(ForegroundProperty, "LabelPrimaryBrush");
                _stage.Child = box;
                return;
            }
        }
        catch (Exception ex) { Log.Error("Quick Look", ex); }
        if (id == _loadId) _stage.Child = await InfoCard(path);
    }

    /// <summary>Leiste unter Video und Musik: Abspielen/Pause, Zeitleiste zum Spulen, Zeit und Lautstärke.</summary>
    private FrameworkElement MediaControls(MediaElement media)
    {
        bool updating = false;
        var state = _player = new MediaPlayerState(media);
        Button Key(string glyph, string tip, Action click)
        {
            var b = new Button { Content = glyph, ToolTip = tip, VerticalAlignment = VerticalAlignment.Center, Focusable = false };
            b.SetResourceReference(StyleProperty, "ToolbarButton");
            b.Click += (_, _) => click();
            return b;
        }
        var play = new Button { Content = "\uE769", FontFamily = new FontFamily("Segoe Fluent Icons"), Width = 34, MinWidth = 34, Height = 30, Padding = new Thickness(0) };
        play.SetResourceReference(StyleProperty, "PushButton");
        play.Focusable = false;
        play.ToolTip = "Wiedergabe/Pause (K)";
        play.Click += (_, _) => state.Toggle();
        var back = Key("\uEB9E", "10 Sekunden zurück (J)", () => state.Skip(-10));
        var forward = Key("\uEB9D", "10 Sekunden vor (L)", () => state.Skip(10));
        Button loop = null!;
        void ShowLoop()
        {
            ((TextBlock)loop.Content).SetResourceReference(TextBlock.ForegroundProperty, _loop ? "AccentBrush" : "LabelSecondaryBrush");
            loop.ToolTip = _loop ? "Wiederholen ist an" : "Wiederholen ist aus";
        }
        loop = Key("\uE8EE", "", () => { _loop = !_loop; ShowLoop(); });
        loop.Content = new TextBlock { Text = "\uE8EE", FontFamily = new FontFamily("Segoe Fluent Icons") };
        ShowLoop();
        var time = new TextBlock { Text = "0:00", Width = 92, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0), FontSize = 12 };
        time.SetResourceReference(TextBlock.ForegroundProperty, "LabelSecondaryBrush");
        var timeline = new Slider { Minimum = 0, Maximum = 1, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        timeline.ValueChanged += (_, e) =>
        {
            if (updating || !media.NaturalDuration.HasTimeSpan) return;
            media.Position = TimeSpan.FromSeconds(e.NewValue);
        };
        var volIcon = Key("\uE767", "Ton aus/an", () => { });
        var volume = new Slider { Minimum = 0, Maximum = 1, Value = media.Volume, Width = 90, VerticalAlignment = VerticalAlignment.Center };
        void ShowMute() => volIcon.Content = media.IsMuted || media.Volume <= 0 ? "\uE74F" : "\uE767";
        volume.ValueChanged += (_, e) => { media.Volume = _volume = e.NewValue; media.IsMuted = false; ShowMute(); };
        volIcon.Click += (_, _) => { media.IsMuted = !media.IsMuted; ShowMute(); };
        media.MediaOpened += (_, _) => { if (media.NaturalDuration.HasTimeSpan) timeline.Maximum = Math.Max(0.1, media.NaturalDuration.TimeSpan.TotalSeconds); };
        media.MediaEnded += (_, _) => state.Ended();
        static string Fmt(TimeSpan t) => t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
        _mediaTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        void Tick()
        {
            if (!media.NaturalDuration.HasTimeSpan) return;
            // Während man zieht, springt der Regler nicht zurück
            if (!timeline.IsMouseCaptureWithin) { updating = true; timeline.Value = media.Position.TotalSeconds; updating = false; }
            time.Text = $"{Fmt(media.Position)} / {Fmt(media.NaturalDuration.TimeSpan)}";
        }
        var timer = _mediaTimer;
        timer.Tick += (_, _) => Tick();
        // In der Pause steht die Zeit still – dann läuft auch kein Zeitgeber
        state.Changed = () =>
        {
            play.Content = state.Playing ? "\uE769" : "\uE768";
            Tick();
            if (state.Playing && _mediaTimer == timer) timer.Start(); else timer.Stop();
        };
        timer.Start();

        var bar = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        DockPanel.SetDock(play, Dock.Left);
        DockPanel.SetDock(volume, Dock.Right);
        DockPanel.SetDock(volIcon, Dock.Right);
        DockPanel.SetDock(time, Dock.Right);
        foreach (var b in new[] { back, forward }) DockPanel.SetDock(b, Dock.Left);
        DockPanel.SetDock(loop, Dock.Right);
        bar.Children.Add(back);
        bar.Children.Add(play);
        bar.Children.Add(forward);
        bar.Children.Add(loop);
        bar.Children.Add(volume);
        bar.Children.Add(volIcon);
        bar.Children.Add(time);
        bar.Children.Add(timeline);
        return bar;
    }

    /// <summary>Musik: Cover (aus der Datei, über Windows), Titel, Interpret und Album – statt einer leeren Fläche.</summary>
    private static async Task<FrameworkElement> AudioCard(string path, MediaElement media)
    {
        ImageSource? cover = null;
        string title = Path.GetFileNameWithoutExtension(path), artist = "", album = "";
        try
        {
            var file = await global::Windows.Storage.StorageFile.GetFileFromPathAsync(path);
            var music = await file.Properties.GetMusicPropertiesAsync();
            if (!string.IsNullOrWhiteSpace(music.Title)) title = music.Title;
            artist = string.IsNullOrWhiteSpace(music.Artist) ? music.AlbumArtist : music.Artist;
            album = music.Album;
            using var thumb = await file.GetThumbnailAsync(global::Windows.Storage.FileProperties.ThumbnailMode.MusicView, 600);
            if (thumb is not null && thumb.Type == global::Windows.Storage.FileProperties.ThumbnailType.Image)
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.StreamSource = thumb.AsStream();
                bmp.EndInit();
                bmp.Freeze();
                cover = bmp;
            }
        }
        catch (Exception ex) { Log.Warn($"Musikdaten: {path}", ex); }

        FrameworkElement art;
        if (cover is not null)
            art = new Border { Width = 260, Height = 260, CornerRadius = new CornerRadius(14), ClipToBounds = true, Background = new ImageBrush(cover) { Stretch = Stretch.UniformToFill } };
        else
        {
            var note = new TextBlock { Text = "\uEC4F", FontFamily = new FontFamily("Segoe Fluent Icons"), FontSize = 96, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            art = new Border { Width = 260, Height = 260, CornerRadius = new CornerRadius(14), Child = note,
                Background = new LinearGradientBrush(Color.FromRgb(0xFF, 0x4F, 0x6E), Color.FromRgb(0xB0, 0x3A, 0xF2), 45) };
        }
        art.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 30, ShadowDepth = 6, Opacity = 0.35 };
        var t = new TextBlock { Text = title, FontSize = 18, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 16, 0, 2) };
        t.SetResourceReference(TextBlock.ForegroundProperty, "LabelPrimaryBrush");
        var a = new TextBlock { Text = string.Join(" – ", new[] { artist, album }.Where(x => !string.IsNullOrWhiteSpace(x))), FontSize = 13, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        a.SetResourceReference(TextBlock.ForegroundProperty, "LabelSecondaryBrush");
        // Das MediaElement spielt nur den Ton ab, braucht aber einen Platz im Fenster
        media.Width = 0; media.Height = 0;
        return new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Children = { art, t, a, media } };
    }

    private static string ReadStart(string path)
    {
        using var reader = new StreamReader(path, detectEncodingFromByteOrderMarks: true);
        var buffer = new char[200_000];
        int n = reader.ReadBlock(buffer, 0, buffer.Length);
        return new string(buffer, 0, n) + (reader.EndOfStream ? "" : "\n…");
    }

    /// <summary>Die ersten Seiten über die PDF-Funktion von Windows – kein fremdes Programm nötig.</summary>
    private static async Task<(List<ImageSource> Pages, int More)?> RenderPdf(string path)
    {
        var result = new List<ImageSource>();
        var file = await global::Windows.Storage.StorageFile.GetFileFromPathAsync(path);
        var doc = await global::Windows.Data.Pdf.PdfDocument.LoadFromFileAsync(file);
        for (uint i = 0; i < Math.Min(doc.PageCount, 8u); i++)
        {
            using var page = doc.GetPage(i);
            using var stream = new global::Windows.Storage.Streams.InMemoryRandomAccessStream();
            await page.RenderToStreamAsync(stream, new global::Windows.Data.Pdf.PdfPageRenderOptions { DestinationWidth = 1400 });
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = stream.AsStream();
            bmp.EndInit();
            bmp.Freeze();
            result.Add(bmp);
        }
        return (result, (int)doc.PageCount - result.Count);
    }

    /// <summary>Für alles andere: großes Symbol, Art, Größe und Datum – wie Quick Look bei unbekannten Dateien.</summary>
    private static async Task<FrameworkElement> InfoCard(string path, string? hint = null)
    {
        bool folder = Directory.Exists(path);
        var icon = await IconService.GetFileIcon(path, folder);
        var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        panel.Children.Add(new Image { Source = icon, Width = 128, Height = 128 });
        panel.Children.Add(new TextBlock { Text = Path.GetFileName(path.TrimEnd('\\')), FontSize = 17, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 14, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 520 });
        string details;
        try
        {
            if (folder)
            {
                var info = new DirectoryInfo(path);
                details = $"Ordner\nGeändert: {info.LastWriteTime:g}";
            }
            else
            {
                var info = new FileInfo(path);
                details = $"{new Finder.FileItem { Path = path, Name = info.Name }.Kind} – {Finder.FileItem.FormatSize(info.Length)}\nGeändert: {info.LastWriteTime:g}";
            }
        }
        catch (Exception) { details = ""; }
        var meta = new TextBlock { Text = details, FontSize = 12, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
        meta.SetResourceReference(TextBlock.ForegroundProperty, "LabelSecondaryBrush");
        panel.Children.Add(meta);
        if (hint is not null)
        {
            var h = new TextBlock { Text = hint, FontSize = 12.5, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 420, Margin = new Thickness(0, 14, 0, 0) };
            h.SetResourceReference(TextBlock.ForegroundProperty, "LabelPrimaryBrush");
            panel.Children.Add(h);
        }
        return panel;
    }
}
