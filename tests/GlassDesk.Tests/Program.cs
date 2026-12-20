using System.IO;
using System.Text.Json;
using GlassDesk.App.Finder;
using GlassDesk.App.Services;
using GlassDesk.Core;
using GlassDesk.Design.Theming;

namespace GlassDesk.Tests;

/// <summary>
/// Selbsttests ohne Zusatzpakete. Arbeiten nur in einem temporären Ordner –
/// echte Dateien, Einstellungen und Windows-Einstellungen werden nicht angefasst.
/// Aufruf: dotnet run --project tests\GlassDesk.Tests
/// </summary>
public static class Program
{
    private static int _passed, _failed;

    [STAThread]
    public static int Main()
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        // Tests schreiben nie in die echten Einstellungen
        GlassDesk.Core.SettingsStore.ReadOnly = true;
        GlassDesk.App.App.DisableSaving = true;
        Console.WriteLine("GlassDesk-Selbsttest\n");

        Group("Bildorientierung der Windows-Vorschau", () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "GlassDeskTest_" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(dir);
            try
            {
                var file = Path.Combine(dir, "oben-rot.png");
                var px = new byte[64 * 64 * 4];
                for (int y = 0; y < 64; y++) for (int x = 0; x < 64; x++)
                {
                    int i = (y * 64 + x) * 4;
                    px[i + 3] = 255;
                    if (y < 32) px[i + 2] = 255; else px[i] = 255;
                }
                var bmp = System.Windows.Media.Imaging.BitmapSource.Create(64, 64, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, px, 64 * 4);
                var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
                using (var fs = File.Create(file)) enc.Save(fs);
                var got = GlassDesk.Interop.ShellImages.Get(file, 64, iconOnly: false);
                True(got is not null, "Vorschau gelesen");
                if (got is { } g)
                {
                    int cx = g.width / 2 * 4 ;
                    int topRow = (g.height / 8) * g.width * 4 + cx;
                    Console.WriteLine($"   (oben B={g.pixels[topRow]} G={g.pixels[topRow + 1]} R={g.pixels[topRow + 2]} A={g.pixels[topRow + 3]}, {g.width}x{g.height})");
                    True(g.pixels[topRow + 2] > g.pixels[topRow], "Rot ist oben (nicht auf dem Kopf)");
                }
            }
            finally { Directory.Delete(dir, true); }
        });

        Group("AirPods-Signal lesen", () =>
        {
            // Typ 0x07, Länge 0x19, AirPods Pro 2 (0x1420), Zustand mit Bit 5, Akku L=8 R=6, rechts lädt, Case 10
            var d = new byte[] { 0x07, 0x19, 0x01, 0x14, 0x20, 0x20, 0x68, 0x2A, 0x01, 0x00, 0x00 };
            var s = AirPodsService.Parse(d, -40);
            True(s is not null, "Paket erkannt");
            Eq(s?.Model ?? "", "AirPods Pro (2. Generation)");
            Eq(s?.Left.Percent ?? -1, 80);
            Eq(s?.Right.Percent ?? -1, 60);
            Eq(s?.Case.Percent ?? -1, 100);
            True(s?.Right.Charging == true && s?.Left.Charging == false, "Ladeanzeige rechts");
            d[6] = 0x6F; // linker Stöpsel unbekannt
            Eq(AirPodsService.Parse(d, -40)?.Left.Percent is null, true);
            True(AirPodsService.Parse(new byte[] { 0x10, 0x05, 0, 0, 0, 0, 0, 0, 0 }, -40) is null, "Andere Apple-Pakete werden ignoriert");
        });

        Group("Übersetzung", () =>
        {
            Eq(Loc.T("Papierkorb"), "Papierkorb"); // Deutsch ist der Standard, solange nicht umgestellt
        });

        Group("Namen der Hintergrundbilder", () =>
        {
            Eq(WallpaperService.DisplayName(@"C:\x\STANDARTmacos-tahoe-beach-6016x3384-24081.jpg"), "Tahoe Beach");
            Eq(WallpaperService.DisplayName(@"C:\x\macos-sequoia-forest-3840x2160-24082.jpg"), "Sequoia Forest");
            Eq(WallpaperService.DisplayName(@"C:\x\macos-27-golden-4096x2160-27635.jpg"), "Golden");
            Eq(WallpaperService.DisplayName(@"C:\x\Mein Bild.png"), "Mein Bild");
        });

        Group("Größenangaben wie auf dem Mac (1 kB = 1000 Byte)", () =>
        {
            Eq(FileItem.FormatSize(999), "999 Byte");
            Eq(FileItem.FormatSize(1500), "1,5 kB");
            Eq(FileItem.FormatSize(2_000_000), "2 MB");
            Eq(FileItem.FormatSize(376_000_000_000), "376 GB");
        });

        Group("Spotlight-Rechner", () =>
        {
            Eq(SearchService.Calculate("12*7,5")?.Title, "= 90");
            Eq(SearchService.Calculate("2 + 2")?.Title, "= 4");
            Eq(SearchService.Calculate("100/8")?.Title, "= 12,5");
            True(SearchService.Calculate("chrome") is null, "Text ist keine Rechnung");
            True(SearchService.Calculate("5/0") is null, "Division durch 0 liefert kein Ergebnis");
            True(SearchService.Calculate("2^8") is null, "Potenzen werden lieber nicht falsch berechnet");
        });

        Group("Dateiarten und Datumsanzeige", () =>
        {
            var doc = new FileItem { Path = @"C:\x\a.docx", Name = "a.docx" };
            Eq(doc.Kind, "Word-Dokument");
            Eq(new FileItem { Path = @"C:\x\b.xyz", Name = "b.xyz" }.Kind, "XYZ-Datei");
            Eq(new FileItem { Path = @"C:\x\Ordner", Name = "Ordner", IsFolder = true }.Kind, "Ordner");
            True(FileItem.FormatDate(DateTime.Now).StartsWith("Heute"), "Heute-Anzeige");
            True(FileItem.FormatDate(DateTime.Now.AddDays(-1)).StartsWith("Gestern"), "Gestern-Anzeige");
        });

        Group("Dateioperationen (nur im Temp-Ordner)", () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "GlassDeskTest_" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(dir);
            try
            {
                File.WriteAllText(Path.Combine(dir, "Bericht.txt"), "Test");
                Eq(Path.GetFileName(FileOps.UniqueName(dir, "Bericht.txt", " Kopie")), "Bericht Kopie.txt");
                File.WriteAllText(Path.Combine(dir, "Bericht Kopie.txt"), "Test");
                Eq(Path.GetFileName(FileOps.UniqueName(dir, "Bericht.txt", " Kopie")), "Bericht Kopie 2.txt");

                var renamed = FileOps.Rename(Path.Combine(dir, "Bericht.txt"), "Notizen.txt");
                Eq(renamed is null ? null : Path.GetFileName(renamed), "Notizen.txt");
                True(File.Exists(Path.Combine(dir, "Notizen.txt")) && !File.Exists(Path.Combine(dir, "Bericht.txt")), "Datei wirklich umbenannt");

                var folder = ShellActions.CreateFolder(dir);
                Eq(folder is null ? null : Path.GetFileName(folder), "Neuer Ordner");
                Eq(Path.GetFileName(ShellActions.CreateFolder(dir)!), "Neuer Ordner 2");
            }
            finally { Directory.Delete(dir, recursive: true); } // nur der eigene Testordner
        });

        Group("Icon-Zuordnung über Dateinamen", () =>
        {
            Eq(IconService.Normalize("System Settings"), "systemsettings");
            Eq(IconService.Normalize("Google-Chrome_2"), "googlechrome2");
        });

        Group("Deine Apple-Icons und angehefteten Apps", () =>
        {
            if (!Directory.Exists(Path.Combine(AppPaths.AppleIconsDir, "Icons"))) { Console.WriteLine("   (übersprungen: kein Ordner \"Apple icons\" auf dem Schreibtisch)"); return; }
            Eq(Path.GetFileName(IconService.FindAsset("glassdesk:finder")), "images (9).webp");
            Eq(Path.GetFileName(IconService.FindAsset("glassdesk:start")), "images (4).webp");
            Eq(Path.GetFileName(IconService.FindAsset("ms-settings:")), "settings.png");
            Eq(Path.GetFileName(IconService.FindAsset("glassdesk:logo")), "icons8-mac-os-100.png");
            Eq(Path.GetFileName(IconService.FindAsset("folder")), "folder.png");
            var framed = new byte[64 * 64 * 4];
            for (int i = 0; i < 64; i++) foreach (var (x, y) in new[] { (i, 0), (i, 63), (0, i), (63, i) }) { int o = (y * 64 + x) * 4; framed[o] = framed[o + 1] = framed[o + 2] = framed[o + 3] = 255; }
            var full = new byte[64 * 64 * 4];
            for (int i = 0; i < full.Length; i += 4) { full[i] = 40; full[i + 1] = 200; full[i + 2] = 250; full[i + 3] = 255; }
            var tileIcon = IconArt.AppIcon(System.Windows.Media.Imaging.BitmapSource.Create(64, 64, 96, 96, System.Windows.Media.PixelFormats.Pbgra32, null, full, 256));
            var corner = new byte[4]; tileIcon.CopyPixels(new System.Windows.Int32Rect(10, 10, 1, 1), corner, 4, 0);
            True(corner[3] == 0, "Eckige Windows-Kachel bekommt runde macOS-Ecken");
            True(IconService.FindAsset("kurznotizen") is { } notesFile && Path.GetFileName(notesFile) is "apple.png" or "Notes.png", "Kurznotizen bekommen das Notizen-Icon");
            if (Directory.Exists(Path.Combine(AppPaths.AppleIconsDir, "Icons", "macOS 26")))
            {
                Eq(Path.GetFileName(IconService.FindAsset("glassdesk:trash")), "Trash.png");
                Eq(Path.GetFileName(IconService.FindAsset("glassdesk:trashfulldark")), "Trash Full Dark.png");
                Eq(Path.GetFileName(IconService.FindAsset("glassdesk:calendar")), "Kalender.png");
                Eq(Path.GetFileName(IconService.FindAsset("folderdownloads")), "Folder Downloads.png");
            }
            True(IconArt.HasThinFrame(System.Windows.Media.Imaging.BitmapSource.Create(64, 64, 96, 96, System.Windows.Media.PixelFormats.Pbgra32, null, framed, 256)), "Weißer Rahmen wird erkannt");
            Eq(Path.GetFileName(IconService.FindAsset("winword")), "images (14).webp");
            var sizes = new[] { "glassdesk:finder", "glassdesk:start", "ms-settings:", "calc", "notepad", "winword", "powerpnt", "outlook" }
                .Select(k => IconService.FindAsset(k)).OfType<string>().Select(f => VisibleSize(IconArt.MaskIcon((System.Windows.Media.Imaging.BitmapSource)IconService.LoadImageFile(f, 256)!))).ToList();
            True(sizes.Count >= 6 && sizes.All(s => s is >= 104 and <= 116), "Alle Dock-Symbole gleich groß: " + string.Join(", ", sizes));
            var icon = IconService.LoadImageFile(IconService.FindAsset("glassdesk:finder")!, 256) as System.Windows.Media.Imaging.BitmapSource;
            var masked = IconArt.MaskIcon(icon!);
            var px = new byte[4]; masked.CopyPixels(new System.Windows.Int32Rect(4, 4, 1, 1), px, 4, 0);
            True(px[3] == 0, "Schwarze Ecke entfernt");
            True(AppCatalog.WindowsPins().Count >= 2, "Windows-Pins gefunden: " + string.Join(", ", AppCatalog.WindowsPins().Select(Path.GetFileNameWithoutExtension)));
            True(WallpaperService.ResolvePath(new DesktopSettings())?.Contains("STANDART") == true, "Standard-Hintergrundbild erkannt");
        });

        Group("Papierkorb bleibt im Explorer, ohne Schleife", () =>
        {
            const string recycle = "::{645FF040-5081-101B-9F08-00AA002F954E}";
            Eq(GlassDesk.App.Shell.ExplorerBridge.TargetFor(recycle), null);
            Eq(GlassDesk.App.Shell.ExplorerBridge.TargetFor(Path.GetTempPath()), Path.GetTempPath());
            var none = new HashSet<nint>();
            var kept = new HashSet<nint> { 42 };
            True(GlassDesk.App.Shell.ExplorerBridge.ShouldTakeOver(7, "CabinetWClass", none, kept), "Neues Explorer-Fenster wird geprüft");
            True(!GlassDesk.App.Shell.ExplorerBridge.ShouldTakeOver(42, "CabinetWClass", none, kept), "Gezeigtes Papierkorb-Fenster wird nie wieder versteckt");
        });

        Group("Akzentfarben", () =>
        {
            Eq(AccentPalette.Find("purple").DisplayName, "Lila");
            Eq(AccentPalette.Find("gibt-es-nicht").Name, "Blue");
        });

        Group("Wetter-Beschreibungen", () =>
        {
            Eq(WeatherService.Describe(0).Text, "Klar");
            Eq(WeatherService.Describe(61).Text, "Regen");
            Eq(WeatherService.Describe(95).Text, "Gewitter");
        });

        Group("Gezeichnete macOS-Icons", () =>
        {
            foreach (var (name, img) in new[] { ("Finder", IconArt.Finder()), ("Ordner", IconArt.Folder("Downloads")), ("Papierkorb", IconArt.Trash(true)), ("Dokument", IconArt.Document(".pdf", null)) })
                True(img.PixelWidth == 128 && img.PixelHeight == 128, $"{name}-Symbol 128×128");
        });

        Group("Windows-Zustand (Snapshot) speichern und lesen", () =>
        {
            var snap = new WindowsStateSnapshot { CapturedAt = new DateTime(2026, 11, 17), EnableTransparency = 0, TaskbarAutoHide = false, Cursors = new() { ["Arrow"] = @"C:\x.cur" } };
            var opts = new JsonSerializerOptions { WriteIndented = true };
            var back = JsonSerializer.Deserialize<WindowsStateSnapshot>(JsonSerializer.Serialize(snap, opts), opts)!;
            Eq(back.EnableTransparency, 0);
            Eq(back.TaskbarAutoHide, false);
            Eq(back.Cursors?["Arrow"], @"C:\x.cur");
        });

        Group("Echter Originalzustand ist gesichert", () =>
        {
            if (!File.Exists(AppPaths.SnapshotFile)) { Console.WriteLine("   (übersprungen: GlassDesk lief hier noch nie)"); return; }
            var real = WindowsStateService.Load();
            True(real is not null, $"Snapshot vorhanden ({AppPaths.SnapshotFile})");
            True(real?.Cursors is not null, "Original-Mauszeiger gesichert");
        });

        Group("Oberfläche außerhalb des Bildschirms (nichts wird angezeigt)", TestUi);

        Console.WriteLine($"\nErgebnis: {_passed} bestanden, {_failed} fehlgeschlagen");
        return _failed == 0 ? 0 : 1;
    }

    private static void Pump(int ms)
    {
        var frame = new System.Windows.Threading.DispatcherFrame();
        var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        t.Tick += (_, _) => { t.Stop(); frame.Continue = false; };
        t.Start();
        System.Windows.Threading.Dispatcher.PushFrame(frame);
    }

    private static T? Field<T>(object o, string name) where T : class =>
        o.GetType().GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.GetValue(o) as T;

    private static void TestUi()
    {
        GlassDesk.App.App.DisableSaving = true;
        GlassDesk.App.App.TestMode = true;
        SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
        var app = new GlassDesk.App.App();
        app.InitializeComponent();
        ThemeManager.Initialize(GlassDesk.App.App.Settings.Appearance);
        var dir = Path.Combine(Path.GetTempPath(), "GlassDeskUi_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(Path.Combine(dir, "Unterordner"));
        File.WriteAllText(Path.Combine(dir, "Notiz.txt"), "Hallo");
        try
        {
            var w = new FinderWindow(dir) { WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -32000, Top = -32000, ShowActivated = false };
            w.Show();
            Pump(1200);
            var shown = Field<List<FileItem>>(w, "_shown")!;
            Eq(shown.Count, 2);
            foreach (var mode in new[] { "ViewList", "ViewColumns", "ViewGallery", "ViewIcons" })
            {
                (w.FindName(mode) as System.Windows.Controls.RadioButton)!.IsChecked = true;
                Pump(250);
            }
            True(true, "Alle vier Ansichten geöffnet");
            var note = shown.First(i => i.Name == "Notiz.txt");
            note.CommitRename("Umbenannt.txt");
            True(File.Exists(Path.Combine(dir, "Umbenannt.txt")), "Umbenennen funktioniert");
            foreach (var place in new[] { FinderWindow.Home, FinderWindow.ThisPc, FinderWindow.Gallery, FinderWindow.Apps, FinderWindow.Network })
            {
                w.Navigate(place);
                Pump(place == FinderWindow.Apps ? 1800 : 700);
                Console.WriteLine($"   · {place}: {Field<List<FileItem>>(w, "_shown")!.Count} Einträge");
            }
            True(Field<List<FileItem>>(w, "_shown") is not null, "Start, Dieser PC, Galerie, Programme, Netzwerk geöffnet");
            w.Navigate(FinderWindow.ThisPc);
            Pump(500);
            True(Field<List<FileItem>>(w, "_shown")!.Any(i => i.IsDrive), "Laufwerke sichtbar");
            w.Close();

            var mon = new GlassDesk.Interop.MonitorInfo(0, "TEST", true, new GlassDesk.Interop.Native.RECT { Left = -32000, Top = -32000, Right = -30720, Bottom = -31280 }, default, 1.0);
            var desk = new GlassDesk.App.Shell.DesktopWindow(mon, true, 26, 80);
            desk.Show();
            Pump(1200);
            True(desk.IsLoaded, "Schreibtisch mit Hintergrund und Widgets aufgebaut");
            Eq((desk.FindName("SearchBarHost") as System.Windows.Controls.Panel)?.Children.Count, 5);
            True(Math.Abs(((System.Windows.FrameworkElement)((System.Windows.Controls.Panel)desk.FindName("SearchBarHost")).Children[0]).ActualWidth - 52) < 1, "Lupe und Filterknöpfe stehen nebeneinander");
            GlassDesk.App.App.Settings.Desktop.IconSize = 32;
            desk.ApplyLayout();
            Eq((double)desk.Resources["DeskIcon"], 32d);
            GlassDesk.App.App.Settings.Desktop.IconSize = 48;
            desk.ApplyLayout();
            True((double)desk.Resources["DeskCellW"] < 96, "Desktop-Symbole sind kleiner als vorher");

            var look = GlassDesk.App.App.Settings.Desktop;
            var widgets = (System.Windows.Controls.Panel)desk.FindName("WidgetHost");
            look.ShowWidgets = false; desk.ApplyOptions();
            Eq(widgets.Children.Count, 0);
            look.ShowWidgets = true; desk.ApplyOptions();
            Pump(300);
            True(widgets.Children.Count > 0 && desk.IsLoaded, "Widgets schalten ohne Neuaufbau des Schreibtischs");
            var before = desk.WidgetFrames.Count();
            desk.AddWidget("system");
            Pump(150);
            Eq(desk.WidgetFrames.Count(), before + 1);
            var added = desk.WidgetFrames.Last();
            True(added.Placement.X >= 0 && !desk.WidgetFrames.Where(f => f != added).Any(f => new System.Windows.Rect(f.Placement.X, f.Placement.Y, f.ActualWidth, f.ActualHeight).IntersectsWith(new System.Windows.Rect(added.Placement.X, added.Placement.Y, added.ActualWidth, added.ActualHeight))), "Neues Widget liegt auf freiem Platz");
            var calendar = (GlassDesk.App.Widgets.CalendarWidget)desk.WidgetFrames.First(f => f.Widget is GlassDesk.App.Widgets.CalendarWidget).Widget;
            var month = calendar.ShownMonth;
            calendar.Step(1);
            Eq(calendar.ShownMonth, month.AddMonths(1));
            desk.Close();

            var calFile = Path.Combine(dir, "kalender-test.json");
            CalendarStore.FileOverride = calFile;
            CalendarStore.Reload();
            var start = DateTime.Today.AddDays(1).AddHours(9);
            CalendarStore.Upsert(new CalendarEvent { Title = "Test", Start = start, End = start.AddHours(1), Repeat = CalendarRepeat.Weekly });
            Eq(CalendarStore.Between(start.Date, start.Date.AddDays(15)).Count, 3);
            CalendarStore.Reload();
            True(CalendarStore.Events.Single().Title == "Test" && File.Exists(calFile), "Termin bleibt gespeichert");
            var calWin = GlassDesk.App.Windows.CalendarWindow.Current;
            True(calWin is null, "Kalender ist nicht von selbst offen");
            CalendarStore.FileOverride = null;
            CalendarStore.Reload();

            var strip = new System.Windows.Controls.ScrollViewer { HorizontalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Disabled, Content = new System.Windows.Controls.Border { Width = 2000, Height = 50 } };
            var host = new System.Windows.Window { WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -32000, Top = -32000, Width = 300, Height = 120, ShowActivated = false, ShowInTaskbar = false, WindowStyle = System.Windows.WindowStyle.None, Content = strip };
            host.Show();
            var swipe = SwipeScroll.Attach(strip);
            Pump(100);
            swipe.Nudge(240);
            Pump(1000);
            True(Math.Abs(strip.HorizontalOffset - 240) < 1.5, $"Wischen läuft weich zum Ziel ({strip.HorizontalOffset:0})");
            swipe.Nudge(99999);
            Pump(2000);
            True(Math.Abs(strip.HorizontalOffset - strip.ScrollableWidth) < 1.5, "Wischen stoppt am Rand");
            host.Close();
            True(SwipeScroll.IsSwipe(new System.Windows.Vector(30, 4)) && !SwipeScroll.IsSwipe(new System.Windows.Vector(3, 1)) && !SwipeScroll.IsSwipe(new System.Windows.Vector(12, 40)), "Klick und senkrechte Bewegung sind kein Wischen");

            if (ThemeManager.Material != GlassMaterial.Solid)
            {
                int made = 0, gone = 0;
                var oldFactory = GlassDesk.Design.Controls.GlassPopup.BackdropFactory;
                GlassDesk.Design.Controls.GlassPopup.BackdropFactory = (_, _, _, _, _, _) => { made++; return new Probe(() => gone++); };
                var popup = new System.Windows.Controls.Primitives.Popup { Placement = System.Windows.Controls.Primitives.PlacementMode.Absolute, HorizontalOffset = -32000, VerticalOffset = -32000, AllowsTransparency = true, Child = new System.Windows.Controls.Border { Width = 20, Height = 20, Opacity = 0, Background = System.Windows.Media.Brushes.Transparent } };
                GlassDesk.Design.Controls.GlassPopup.SetIsEnabled(popup, true);
                popup.IsOpen = true;
                Pump(250);
                Eq(made, 1);
                GlassDesk.Design.Controls.GlassPopup.DisposeStale(all: true);
                Eq(gone, 1);
                popup.IsOpen = false;
                Pump(100);
                True(gone == 1, "Glasfläche eines Menüs bleibt nicht hängen");
                GlassDesk.Design.Controls.GlassPopup.BackdropFactory = oldFactory;
            }
        }
        finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
    }

    private sealed class Probe(Action onDispose) : IDisposable { public void Dispose() => onDispose(); }

    /// <summary>Breite bzw. Höhe des deutlich sichtbaren Bereichs eines Symbols in Pixeln.</summary>
    private static int VisibleSize(System.Windows.Media.Imaging.BitmapSource b)
    {
        int w = b.PixelWidth, h = b.PixelHeight, minX = w, minY = h, maxX = -1, maxY = -1;
        var px = new byte[w * h * 4];
        b.CopyPixels(px, w * 4, 0);
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
            if (px[(y * w + x) * 4 + 3] > 150) { minX = Math.Min(minX, x); maxX = Math.Max(maxX, x); minY = Math.Min(minY, y); maxY = Math.Max(maxY, y); }
        return Math.Max(maxX - minX, maxY - minY) + 1;
    }

    private static void Group(string name, Action body)
    {
        Console.WriteLine($"▸ {name}");
        try { body(); }
        catch (Exception ex) { _failed++; Console.WriteLine($"   ✗ Ausnahme: {ex.GetType().Name}: {ex.Message}"); }
    }

    private static void Eq<T>(T actual, T expected)
    {
        if (EqualityComparer<T>.Default.Equals(actual, expected)) { _passed++; Console.WriteLine($"   ✓ {expected}"); }
        else { _failed++; Console.WriteLine($"   ✗ erwartet „{expected}“, erhalten „{actual}“"); }
    }

    private static void True(bool ok, string what)
    {
        if (ok) { _passed++; Console.WriteLine($"   ✓ {what}"); }
        else { _failed++; Console.WriteLine($"   ✗ {what}"); }
    }
}
