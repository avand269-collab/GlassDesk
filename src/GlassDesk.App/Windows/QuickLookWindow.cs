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
    private static readonly string[] VideoExt = [".mp4", ".mov", ".m4v", ".wmv", ".avi", ".mkv", ".mp3", ".wav", ".m4a", ".wma", ".aac", ".flac"];
    private static readonly string[] TextExt = [".txt", ".md", ".log", ".json", ".xml", ".csv", ".ini", ".cfg", ".yaml", ".yml", ".cs", ".js", ".ts", ".py", ".html", ".css", ".ps1", ".bat", ".cmd", ".xaml", ".csproj", ".sln", ".c", ".cpp", ".h", ".java", ".lua", ".sql"];

    private static QuickLookWindow? _open;

    private readonly IReadOnlyList<string> _files;
    private int _index;
    private readonly TextBlock _name = new() { FontSize = 13, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Border _stage = new() { ClipToBounds = true };
    private MediaElement? _media;
    private int _loadId;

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

        var bar = new DockPanel { Height = 44, Margin = new Thickness(84, 0, 12, 0), LastChildFill = true };
        DockPanel.SetDock(open, Dock.Right);
        bar.Children.Add(open);
        bar.Children.Add(_name);

        var root = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        root.Children.Add(bar);
        root.Children.Add(_stage);
        Content = root;

        PreviewKeyDown += OnKey;
        Closed += (_, _) => { StopMedia(); if (_open == this) _open = null; };
        Show(_index);
    }

    /// <summary>Öffnet Quick Look oder schließt es, falls es schon offen ist (wie die Leertaste am Mac).</summary>
    public static void Toggle(IReadOnlyList<string> files, int index, Window? owner)
    {
        if (_open is { } w) { w.Close(); return; }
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
            case Key.Left or Key.Up when _index > 0: Show(_index - 1); break;
            case Key.Right or Key.Down when _index < _files.Count - 1: Show(_index + 1); break;
            case Key.Enter: ShellActions.OpenFile(_files[_index]); Close(); break;
            default: return;
        }
        e.Handled = true;
    }

    private void StopMedia()
    {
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

        try
        {
            if (ImageExt.Contains(ext) && await IconService.GetThumbnail(path, 1600) is { } img)
            {
                if (id != _loadId) return;
                _stage.Child = new Image { Source = img, Stretch = Stretch.Uniform, Margin = new Thickness(12, 0, 12, 12), StretchDirection = StretchDirection.DownOnly };
                return;
            }
            if (VideoExt.Contains(ext))
            {
                _media = new MediaElement { Source = new Uri(path), LoadedBehavior = MediaState.Manual, Stretch = Stretch.Uniform, Margin = new Thickness(12, 0, 12, 12) };
                _stage.Child = _media;
                _media.Play();
                return;
            }
            if (ext == ".pdf" && await RenderPdf(path) is { Count: > 0 } pages)
            {
                if (id != _loadId) return;
                var stack = new StackPanel { Margin = new Thickness(12, 0, 12, 12) };
                foreach (var p in pages) stack.Children.Add(new Border { Margin = new Thickness(0, 0, 0, 10), Background = Brushes.White, Child = new Image { Source = p, Stretch = Stretch.Uniform } });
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

    private static string ReadStart(string path)
    {
        using var reader = new StreamReader(path, detectEncodingFromByteOrderMarks: true);
        var buffer = new char[200_000];
        int n = reader.ReadBlock(buffer, 0, buffer.Length);
        return new string(buffer, 0, n) + (reader.EndOfStream ? "" : "\n…");
    }

    /// <summary>Die ersten Seiten über die PDF-Funktion von Windows – kein fremdes Programm nötig.</summary>
    private static async Task<List<ImageSource>> RenderPdf(string path)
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
        return result;
    }

    /// <summary>Für alles andere: großes Symbol, Art, Größe und Datum – wie Quick Look bei unbekannten Dateien.</summary>
    private static async Task<FrameworkElement> InfoCard(string path)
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
                details = $"{Finder.FileItem.FormatSize(info.Length)}\nGeändert: {info.LastWriteTime:g}";
            }
        }
        catch (Exception) { details = ""; }
        var meta = new TextBlock { Text = details, FontSize = 12, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
        meta.SetResourceReference(TextBlock.ForegroundProperty, "LabelSecondaryBrush");
        panel.Children.Add(meta);
        return panel;
    }
}
