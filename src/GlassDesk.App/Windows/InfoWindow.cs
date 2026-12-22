using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using GlassDesk.App.Finder;
using GlassDesk.App.Services;
using GlassDesk.Core;
using GlassDesk.Design.Controls;

namespace GlassDesk.App.Windows;

/// <summary>
/// „Informationen“ wie am Mac: Symbol, Name, Art, Größe, Ort, Daten, Schreibschutz und „Öffnen mit“.
/// Alles aus dem Windows-Dialog bleibt über „Windows-Eigenschaften …“ erreichbar.
/// </summary>
public sealed class InfoWindow : GlassWindow
{
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int AssocQueryString(int flags, int str, string assoc, string? extra, StringBuilder? outText, ref uint size);

    private readonly string _path;
    private readonly StackPanel _rows = new();
    private TextBlock? _sizeValue;
    private CancellationTokenSource? _sizeCts;

    public static void ShowFor(string path)
    {
        var existing = Application.Current.Windows.OfType<InfoWindow>().FirstOrDefault(w => string.Equals(w._path, path, StringComparison.OrdinalIgnoreCase));
        if (existing is not null) { existing.Activate(); return; }
        new InfoWindow(path).Show();
    }

    private InfoWindow(string path)
    {
        _path = path;
        Width = 340;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        TitleBarHeight = 40;
        WindowCornerRadius = new CornerRadius(16);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Title = Loc.T("Informationen") + " – " + DisplayName(path);
        FontFamily = (FontFamily)FindResource("SystemFont");

        var lights = new TrafficLights { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(16, 14, 0, 0) };
        var root = new StackPanel { Margin = new Thickness(18, 6, 18, 18) };
        Build(root);
        Content = new DockPanel { Children = { lights, root } };
        DockPanel.SetDock(lights, Dock.Top);
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && Keyboard.FocusedElement is not TextBox) Close(); };
        Closed += (_, _) => _sizeCts?.Cancel();
    }

    private static string DisplayName(string path) => Path.GetFileName(path.TrimEnd('\\')) is { Length: > 0 } n ? n : path;

    private void Build(StackPanel root)
    {
        bool isDir = Directory.Exists(_path);
        bool isDrive = isDir && Path.GetPathRoot(_path)?.TrimEnd('\\') == _path.TrimEnd('\\');
        FileSystemInfo info = isDir ? new DirectoryInfo(_path) : new FileInfo(_path);
        var item = FileItem.From(info);

        // Kopf: Symbol, Name, Art und Größe
        var icon = new Image { Width = 64, Height = 64, Margin = new Thickness(0, 0, 14, 0) };
        if (item is not null) _ = IconService.GetFileIcon(_path, isDir).ContinueWith(t => Dispatcher.BeginInvoke(() => icon.Source = t.Result), TaskScheduler.Default);
        var name = new TextBox { Text = isDrive ? _path : item?.EditName ?? DisplayName(_path), FontSize = 15, FontWeight = FontWeights.SemiBold, IsReadOnly = isDrive, Padding = new Thickness(4, 2, 4, 2) };
        name.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            if (FileOps.Rename(_path, name.Text.Trim()) is { } renamed) { Close(); ShowFor(renamed); }
        };
        var kind = new TextBlock { Text = Loc.T(item is null ? "" : FileItem.KindOf(item)), Style = (Style)FindResource("SecondaryText") };
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        DockPanel.SetDock(icon, Dock.Left);
        head.Children.Add(icon);
        head.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { name, kind } });
        root.Children.Add(head);

        root.Children.Add(Group("Allgemein", _rows));
        if (isDrive) AddDrive();
        else
        {
            _sizeValue = Row("Größe", isDir ? Loc.T("Wird berechnet …") : SizeLine(((FileInfo)info).Length));
            if (isDir) CountFolder();
        }
        Row("Ort", Path.GetDirectoryName(_path.TrimEnd('\\')) ?? _path, copyable: true);
        Row("Erstellt", FileItem.FormatDate(info.CreationTime));
        Row("Geändert", FileItem.FormatDate(info.LastWriteTime));
        Row("Zuletzt geöffnet", FileItem.FormatDate(info.LastAccessTime));

        if (!isDrive)
        {
            var flags = new StackPanel();
            flags.Children.Add(Flag("Geschützt (schreibgeschützt)", FileAttributes.ReadOnly, info));
            flags.Children.Add(Flag("Versteckt", FileAttributes.Hidden, info));
            root.Children.Add(Group("Eigenschaften", flags));
        }

        if (!isDir)
        {
            var app = DefaultApp(Path.GetExtension(_path));
            var open = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            var change = new Button { Content = Loc.T("Ändern …"), Margin = new Thickness(8, 0, 0, 0) };
            change.SetResourceReference(StyleProperty, "PushButton");
            change.Click += (_, _) => FileOps.OpenWith(_path);
            DockPanel.SetDock(change, Dock.Right);
            open.Children.Add(change);
            open.Children.Add(new TextBlock { Text = app ?? Loc.T("Keine App festgelegt"), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            root.Children.Add(Group("Öffnen mit", open));
        }

        var windows = new Button { Content = Loc.T("Windows-Eigenschaften …"), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        windows.SetResourceReference(StyleProperty, "PushButton");
        windows.ToolTip = Loc.T("Sicherheit, Freigabe, Vorgängerversionen, Details und alles Weitere von Windows");
        windows.Click += (_, _) => ShellActions.ShowWindowsProperties(_path);
        root.Children.Add(windows);
    }

    private FrameworkElement Group(string title, UIElement content)
    {
        var box = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 4, 0, 10), Child = content };
        box.SetResourceReference(Border.BackgroundProperty, "GroupFillBrush");
        return new StackPanel { Children = { new TextBlock { Text = Loc.T(title), Style = (Style)FindResource("GroupTitleText"), Margin = new Thickness(2, 0, 0, 2) }, box } };
    }

    private TextBlock Row(string label, string value, bool copyable = false)
    {
        var v = new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(10, 0, 0, 0) };
        if (copyable) { v.Cursor = Cursors.Hand; v.ToolTip = Loc.T("Klicken zum Kopieren"); v.MouseLeftButtonUp += (_, _) => Clipboard.SetText(value); }
        var l = new TextBlock { Text = Loc.T(label), Width = 112, Style = (Style)FindResource("SecondaryText") };
        var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
        DockPanel.SetDock(l, Dock.Left);
        row.Children.Add(l);
        row.Children.Add(v);
        _rows.Children.Add(row);
        return v;
    }

    private static string SizeLine(long bytes) => $"{FileItem.FormatSize(bytes)} ({bytes:N0} Byte)";

    private void AddDrive()
    {
        try
        {
            var d = new DriveInfo(_path);
            long total = d.TotalSize, free = d.AvailableFreeSpace, used = total - free;
            Row("Kapazität", FileItem.FormatSize(total));
            Row("Belegt", FileItem.FormatSize(used));
            Row("Verfügbar", FileItem.FormatSize(free));
            Row("Dateisystem", d.DriveFormat);
            var bar = new ProgressBar { Height = 6, Minimum = 0, Maximum = 1, Value = total > 0 ? (double)used / total : 0, Margin = new Thickness(0, 6, 0, 2), BorderThickness = new Thickness(0) };
            bar.SetResourceReference(ProgressBar.ForegroundProperty, "AccentBrush");
            bar.SetResourceReference(ProgressBar.BackgroundProperty, "SliderTrackBrush");
            _rows.Children.Add(bar);
        }
        catch (Exception ex) { Row("Speicher", Loc.T("Nicht verfügbar")); Log.Warn($"Laufwerk {_path}", ex); }
    }

    private async void CountFolder()
    {
        var cts = _sizeCts = new CancellationTokenSource();
        long bytes = 0; int files = 0, folders = 0;
        try
        {
            await Task.Run(() =>
            {
                var opts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 };
                foreach (var e in new DirectoryInfo(_path).EnumerateFileSystemInfos("*", opts))
                {
                    cts.Token.ThrowIfCancellationRequested();
                    if (e is FileInfo f) { bytes += f.Length; files++; } else folders++;
                }
            }, cts.Token);
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex)
        {
            Log.Warn($"Ordnergröße nicht lesbar: {_path}", ex);
            if (_sizeValue is not null) _sizeValue.Text = Loc.T("Nicht verfügbar"); // keine halbe Summe als Ergebnis ausgeben
            return;
        }
        if (_sizeValue is not null) _sizeValue.Text = $"{SizeLine(bytes)}\n{files:N0} {Loc.T("Dateien")}, {folders:N0} {Loc.T("Ordner")}";
    }

    private CheckBox Flag(string label, FileAttributes flag, FileSystemInfo info)
    {
        var box = new CheckBox { Content = Loc.T(label), IsChecked = (info.Attributes & flag) != 0, Margin = new Thickness(0, 3, 0, 3) };
        box.Click += (_, _) =>
        {
            try
            {
                info.Refresh();
                info.Attributes = box.IsChecked == true ? info.Attributes | flag : info.Attributes & ~flag;
            }
            catch (Exception ex)
            {
                box.IsChecked = !box.IsChecked;
                MacAlert.Show(this, "Ändern nicht möglich", ex.Message, AlertKind.Warning);
            }
        };
        return box;
    }

    /// <summary>Name der Standard-App für eine Dateiendung (wie im Windows-Dialog „Öffnen mit“).</summary>
    private static string? DefaultApp(string ext)
    {
        if (string.IsNullOrEmpty(ext)) return null;
        const int ASSOCSTR_FRIENDLYAPPNAME = 4;
        uint size = 0;
        if (AssocQueryString(0, ASSOCSTR_FRIENDLYAPPNAME, ext, null, null, ref size) != 1 || size == 0) return null;
        var sb = new StringBuilder((int)size);
        return AssocQueryString(0, ASSOCSTR_FRIENDLYAPPNAME, ext, null, sb, ref size) == 0 ? sb.ToString() : null;
    }
}
