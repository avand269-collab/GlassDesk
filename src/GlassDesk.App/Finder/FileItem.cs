using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using GlassDesk.App.Services;

namespace GlassDesk.App.Finder;

public enum FileItemType { File, App, Drive }

/// <summary>Eine Datei, ein Ordner, ein Laufwerk oder eine App in Finder und auf dem Schreibtisch.</summary>
public sealed class FileItem : INotifyPropertyChanged
{
    private static CultureInfo De => Services.Loc.Culture;
    private ImageSource? _icon;
    private bool _iconRequested, _selected, _renaming;

    public static event Action? Renamed;

    public required string Path { get; init; }
    public required string Name { get; init; }
    public bool IsFolder { get; init; }
    public long Size { get; init; }
    public DateTime Modified { get; init; }
    public DateTime Created { get; init; }
    public bool IsHidden { get; init; }
    public string? Location { get; init; }
    public FileItemType Type { get; init; }
    public bool Removable { get; init; }
    public double DriveUsed { get; init; }
    public string DriveText { get; init; } = "";
    /// <summary>Für Apps, die nur in GlassDesk liegen: Umbenennen ändert keine Datei.</summary>
    public Action<string>? RenameHandler { get; init; }

    public bool IsDrive => Type == FileItemType.Drive;
    public bool IsApp => Type == FileItemType.App;
    public bool IsRealFile => Type == FileItemType.File;
    public string Extension => IsFolder || !IsRealFile ? string.Empty : System.IO.Path.GetExtension(Path);
    public string Kind => KindOf(this);
    private long? _folderBytes;
    /// <summary>Größe eines Ordners, sobald sie im Hintergrund ausgerechnet ist.</summary>
    public long? FolderBytes { get => _folderBytes; set { _folderBytes = value; Raise(nameof(SizeText)); } }
    public string SizeText => IsDrive ? DriveText : IsFolder ? (_folderBytes is { } b ? FormatSize(b) : "--") : !IsRealFile ? "--" : FormatSize(Size);
    public string ModifiedText => FormatDate(Modified);
    public string CreatedText => FormatDate(Created);
    public double Opacity => IsHidden ? 0.55 : 1.0;

    public bool IsSelected { get => _selected; set { if (_selected != value) { _selected = value; Raise(); } } }
    public bool IsRenaming { get => _renaming; set { if (_renaming != value) { _renaming = value; Raise(); } } }

    /// <summary>Text im Umbenennen-Feld (Verknüpfungen ohne ".lnk", wie in Windows).</summary>
    public string EditName => !IsRealFile ? Name : Extension.Equals(".lnk", StringComparison.OrdinalIgnoreCase) || Extension.Equals(".url", StringComparison.OrdinalIgnoreCase) ? Name : System.IO.Path.GetFileName(Path.TrimEnd('\\'));

    public void CommitRename(string text)
    {
        IsRenaming = false;
        text = text.Trim();
        if (text.Length == 0 || text == EditName) return;
        if (RenameHandler is not null) { RenameHandler(text); return; }
        if (Extension.Equals(".lnk", StringComparison.OrdinalIgnoreCase) || Extension.Equals(".url", StringComparison.OrdinalIgnoreCase)) text += Extension;
        if (FileOps.Rename(Path, text) is not null) Renamed?.Invoke();
    }

    public ImageSource? Icon
    {
        get
        {
            if (!_iconRequested)
            {
                _iconRequested = true;
                var dispatcher = Application.Current.Dispatcher;
                var task = Type switch
                {
                    FileItemType.App => IconService.GetAppsFolderIcon(Path, Name),
                    FileItemType.Drive => IconService.GetDriveIcon(Removable),
                    _ => IconService.GetFileIcon(Path, IsFolder),
                };
                _ = task.ContinueWith(t =>
                {
                    if (t.Status == TaskStatus.RanToCompletion) dispatcher.BeginInvoke(() => { _icon = t.Result; Raise(nameof(Icon)); }, System.Windows.Threading.DispatcherPriority.Background);
                }, TaskScheduler.Default);
            }
            return _icon;
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Raise([CallerMemberName] string? p = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(p));

    public static FileItem? From(FileSystemInfo info, string? location = null)
    {
        try
        {
            bool folder = (info.Attributes & FileAttributes.Directory) != 0;
            var ext = info.Extension.ToLowerInvariant();
            return new FileItem
            {
                Path = info.FullName,
                Name = !folder && ext is ".lnk" or ".url" ? System.IO.Path.GetFileNameWithoutExtension(info.Name) : info.Name,
                IsFolder = folder,
                Size = info is FileInfo fi ? fi.Length : 0,
                Modified = info.LastWriteTime,
                Created = info.CreationTime,
                IsHidden = (info.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0 || info.Name.StartsWith('.'),
                Location = location,
            };
        }
        catch (Exception) { return null; }
    }

    public static string FormatSize(long bytes)
    {
        if (bytes < 1000) return $"{bytes} Byte";
        string[] units = ["kB", "MB", "GB", "TB"];
        double v = bytes;
        int u = -1;
        while (v >= 1000 && u < units.Length - 1) { v /= 1000; u++; }
        return v.ToString(v < 10 ? "0.#" : "0", De) + " " + units[u];
    }

    public static string FormatDate(DateTime d)
    {
        if (d == default) return "--";
        var today = DateTime.Today;
        if (d.Date == today) return $"Heute, {d:HH:mm}";
        if (d.Date == today.AddDays(-1)) return $"Gestern, {d:HH:mm}";
        return d.ToString("dd.MM.yyyy, HH:mm", De);
    }

    private static readonly Dictionary<string, string> Kinds = new(StringComparer.OrdinalIgnoreCase)
    {
        [".pdf"] = "PDF-Dokument", [".doc"] = "Word-Dokument", [".docx"] = "Word-Dokument", [".xls"] = "Excel-Tabelle",
        [".xlsx"] = "Excel-Tabelle", [".csv"] = "CSV-Tabelle", [".ppt"] = "PowerPoint-Präsentation", [".pptx"] = "PowerPoint-Präsentation",
        [".txt"] = "Textdokument", [".md"] = "Markdown-Dokument", [".rtf"] = "RTF-Dokument", [".json"] = "JSON-Datei",
        [".zip"] = "ZIP-Archiv", [".rar"] = "RAR-Archiv", [".7z"] = "7-Zip-Archiv", [".iso"] = "Datenträgerabbild",
        [".jpg"] = "JPEG-Bild", [".jpeg"] = "JPEG-Bild", [".png"] = "PNG-Bild", [".gif"] = "GIF-Bild", [".webp"] = "WebP-Bild",
        [".heic"] = "HEIC-Bild", [".bmp"] = "BMP-Bild", [".svg"] = "SVG-Grafik",
        [".flp"] = "Musikprojekt", [".als"] = "Musikprojekt", [".mid"] = "MIDI-Datei", [".mp3"] = "MP3-Audio", [".wav"] = "WAV-Audio", [".flac"] = "FLAC-Audio", [".m4a"] = "MPEG-4-Audio",
        [".mp4"] = "MPEG-4-Film", [".mov"] = "QuickTime-Film", [".mkv"] = "Matroska-Video", [".avi"] = "AVI-Video",
        [".exe"] = "Programm", [".msi"] = "Installationspaket", [".lnk"] = "Verknüpfung", [".url"] = "Internet-Verknüpfung",
        [".html"] = "HTML-Dokument", [".py"] = "Python-Skript", [".cs"] = "C#-Quelltext", [".js"] = "JavaScript", [".ps1"] = "PowerShell-Skript",
    };

    public static string KindOf(FileItem f)
    {
        if (f.IsApp) return "Programm";
        if (f.IsDrive) return f.Removable ? "Wechseldatenträger" : "Laufwerk";
        if (f.IsFolder) return "Ordner";
        var ext = f.Extension;
        if (Kinds.TryGetValue(ext, out var k)) return k;
        return string.IsNullOrEmpty(ext) ? "Dokument" : ext.TrimStart('.').ToUpperInvariant() + "-Datei";
    }
}

/// <summary>Umbenennen direkt am Symbol – wie im Windows-Explorer (Eingabe = fertig, Esc = abbrechen).</summary>
public sealed class InlineRename : TextBox
{
    private bool _done;

    public InlineRename()
    {
        SetResourceReference(StyleProperty, typeof(TextBox));
        MinHeight = 20;
        IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is not true || DataContext is not FileItem item) return;
            _done = false;
            Text = item.EditName;
            Dispatcher.BeginInvoke(() =>
            {
                Focus();
                Keyboard.Focus(this);
                int dot = item.IsFolder ? -1 : Text.LastIndexOf('.');
                Select(0, dot > 0 ? dot : Text.Length);
            }, System.Windows.Threading.DispatcherPriority.Input);
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Finish(commit: true); e.Handled = true; }
            else if (e.Key == Key.Escape) { Finish(commit: false); e.Handled = true; }
        };
        LostKeyboardFocus += (_, _) => Finish(commit: true);
    }

    private void Finish(bool commit)
    {
        if (_done || DataContext is not FileItem item || !item.IsRenaming) return;
        _done = true;
        if (commit) item.CommitRename(Text); else item.IsRenaming = false;
    }
}

/// <summary>Auswahlrahmen: Maustaste halten und ziehen wählt mehrere Dateien aus (wie in Windows).</summary>
public sealed class MarqueeSelector
{
    private sealed class Box : Adorner
    {
        public Rect Rect;
        public Box(UIElement e) : base(e) { IsHitTestVisible = false; }
        protected override void OnRender(DrawingContext dc)
        {
            var accent = (Color)Application.Current.FindResource("AccentColor");
            var fill = new SolidColorBrush(Color.FromArgb(0x40, accent.R, accent.G, accent.B));
            dc.DrawRoundedRectangle(fill, new Pen(new SolidColorBrush(accent), 1), Rect, 3, 3);
        }
    }

    private readonly FrameworkElement _host;
    private readonly Func<IEnumerable<(FrameworkElement element, FileItem item)>> _containers;
    private readonly Action<IReadOnlyList<FileItem>> _apply;
    private Box? _box;
    private Point _start;
    private HashSet<FileItem> _base = new();

    public MarqueeSelector(FrameworkElement host, Func<IEnumerable<(FrameworkElement, FileItem)>> containers, Action<IReadOnlyList<FileItem>> apply)
    {
        _host = host; _containers = containers; _apply = apply;
        host.PreviewMouseMove += (_, e) => { if (_box is not null) Update(e.GetPosition(_host)); };
        host.PreviewMouseLeftButtonUp += (_, e) => { if (_box is not null) { End(); e.Handled = true; } };
        host.LostMouseCapture += (_, _) => End();
    }

    public void Begin(Point p, IEnumerable<FileItem> keep)
    {
        var layer = AdornerLayer.GetAdornerLayer(_host);
        if (layer is null) return;
        _start = p;
        _base = keep.ToHashSet();
        _box = new Box(_host);
        layer.Add(_box);
        _host.CaptureMouse();
        _apply(_base.ToList());
    }

    private void Update(Point p)
    {
        var r = new Rect(_start, p);
        _box!.Rect = r;
        _box.InvalidateVisual();
        var selected = new List<FileItem>(_base);
        foreach (var (el, item) in _containers())
        {
            if (!el.IsVisible || selected.Contains(item)) continue;
            var pos = el.TransformToAncestor(_host).Transform(new Point(0, 0));
            if (r.IntersectsWith(new Rect(pos, el.RenderSize))) selected.Add(item);
        }
        _apply(selected);
    }

    private void End()
    {
        if (_box is null) return;
        AdornerLayer.GetAdornerLayer(_host)?.Remove(_box);
        _box = null;
        if (_host.IsMouseCaptured) _host.ReleaseMouseCapture();
    }
}
