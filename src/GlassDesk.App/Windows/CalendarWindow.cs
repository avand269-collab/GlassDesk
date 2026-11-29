using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using GlassDesk.App.Services;
using GlassDesk.Core;
using GlassDesk.Design.Controls;
using GlassDesk.Design.Theming;

namespace GlassDesk.App.Windows;

/// <summary>Kalender-App im Stil von macOS: Tag, Woche, Monat und Jahr mit eigenen Terminen.</summary>
public sealed class CalendarWindow : GlassWindow
{
    private const double HourHeight = 48;
    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");
    private static readonly string[] DayNames = ["Mo", "Di", "Mi", "Do", "Fr", "Sa", "So"];

    public static CalendarWindow? Current { get; private set; }
    public static event Action? StateChanged;

    private readonly TextBlock _title = new();
    private readonly Grid _view = new() { ClipToBounds = true };
    private readonly TranslateTransform _slide = new();
    private readonly StackPanel _sidebar = new() { Margin = new Thickness(14, 0, 14, 12) };
    private readonly Border _inspector = new() { Width = 0, ClipToBounds = true };
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromMinutes(1) };
    private string _mode = "Month";
    private DateTime _date = DateTime.Today;
    private Point _press;

    public static void Open(DateTime? date)
    {
        if (Current is null)
        {
            Current = new CalendarWindow();
            Current.Closed += (_, _) => { Current = null; StateChanged?.Invoke(); MemoryService.Schedule(); };
            Current.Show();
            StateChanged?.Invoke();
        }
        if (Current.WindowState == WindowState.Minimized) Current.WindowState = WindowState.Normal;
        Current.Activate();
        if (date is { } d) { Current._date = d.Date; Current.Render(0); }
    }

    private CalendarWindow()
    {
        Title = "Kalender";
        Width = 1120; Height = 760; MinWidth = 820; MinHeight = 540;
        Material = GlassMaterial.Solid;
        TitleBarHeight = 58;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var side = new GlassPanel { Margin = new Thickness(8), CornerRadius = new CornerRadius(18) };
        side.SetResourceReference(BackgroundProperty, "SidebarPanelBrush");
        var lights = new TrafficLights { Margin = new Thickness(14, 14, 0, 18), HorizontalAlignment = HorizontalAlignment.Left };
        DockPanel.SetDock(lights, Dock.Top);
        side.Content = new DockPanel { Children = { lights, new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _sidebar } } };

        _title.Style = (Style)FindResource("Title1Text");
        _title.VerticalAlignment = VerticalAlignment.Center;
        var tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var modes = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (label, tag) in new[] { ("Tag", "Day"), ("Woche", "Week"), ("Monat", "Month"), ("Jahr", "Year") })
        {
            var r = new RadioButton { Content = label, GroupName = "calendar-view", Style = (Style)FindResource("SegmentRadio"), IsChecked = tag == _mode };
            System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(r, true);
            r.Checked += (_, _) => { _mode = tag; Render(0); };
            modes.Children.Add(r);
        }
        tools.Children.Add(new Border { Style = (Style)FindResource("SegmentedControl"), Child = modes, Margin = new Thickness(0, 0, 14, 0) });
        tools.Children.Add(Tool("", "Zurück", () => Move(-1)));
        var today = new Button { Content = "Heute", Margin = new Thickness(2, 0, 2, 0) };
        System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(today, true);
        today.Click += (_, _) => { _date = DateTime.Today; Render(0); };
        tools.Children.Add(today);
        tools.Children.Add(Tool("", "Weiter", () => Move(1)));
        tools.Children.Add(Tool("", "Neuer Termin", () => NewEvent(_date.Add(DefaultTime()))));
        DockPanel.SetDock(tools, Dock.Right);
        var header = new DockPanel { Margin = new Thickness(14, 0, 16, 0), Children = { tools, _title } };

        _view.RenderTransform = _slide;
        _view.PreviewMouseLeftButtonDown += (_, e) => _press = e.GetPosition(this);
        _view.PreviewMouseLeftButtonUp += (_, e) =>
        {
            var d = e.GetPosition(this) - _press;
            if (Math.Abs(d.X) > 80 && Math.Abs(d.X) > Math.Abs(d.Y) * 1.5) Move(d.X < 0 ? 1 : -1); // seitlich wischen
        };
        _view.PreviewMouseWheel += (_, e) =>
        {
            if (_mode is "Week" or "Day" && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) return;
            Move(e.Delta < 0 ? 1 : -1);
            e.Handled = true;
        };

        var main = new Grid();
        main.RowDefinitions.Add(new RowDefinition { Height = new GridLength(58) });
        main.RowDefinitions.Add(new RowDefinition());
        main.Children.Add(header);
        Grid.SetRow(_view, 1);
        main.Children.Add(_view);

        var root = new Grid();
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(236) });
        root.ColumnDefinitions.Add(new ColumnDefinition());
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        root.Children.Add(side);
        Grid.SetColumn(main, 1);
        root.Children.Add(main);
        Grid.SetColumn(_inspector, 2);
        root.Children.Add(_inspector);
        Content = root;

        CalendarStore.Changed += OnStoreChanged;
        _clock.Tick += (_, _) => { if (_mode is "Day" or "Week") Render(0); };
        Loaded += (_, _) => { Render(0); _clock.Start(); };
        Closed += (_, _) => { CalendarStore.Changed -= OnStoreChanged; _clock.Stop(); };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && _inspector.Width > 0) { CloseInspector(); e.Handled = true; }
            else if (Keyboard.FocusedElement is TextBox) return;
            else if (e.Key == Key.Left) { Move(-1); e.Handled = true; }
            else if (e.Key == Key.Right) { Move(1); e.Handled = true; }
            else if (e.Key == Key.T) { _date = DateTime.Today; Render(0); e.Handled = true; }
        };
    }

    private void OnStoreChanged() => Render(0);
    private static TimeSpan DefaultTime() => TimeSpan.FromHours(Math.Clamp(DateTime.Now.Hour + 1, 8, 22));
    private static DateTime MondayOf(DateTime d) => d.Date.AddDays(-(((int)d.DayOfWeek + 6) % 7));

    private Button Tool(string glyph, string tip, Action click)
    {
        var b = new Button { Style = (Style)FindResource("ToolbarButton"), Content = glyph, ToolTip = tip };
        b.Click += (_, _) => click();
        return b;
    }

    private void Move(int direction)
    {
        _date = _mode switch
        {
            "Day" => _date.AddDays(direction),
            "Week" => _date.AddDays(7 * direction),
            "Year" => _date.AddYears(direction),
            _ => _date.AddMonths(direction),
        };
        Render(direction);
    }

    private void Render(int direction)
    {
        _view.Children.Clear();
        _title.Text = _mode switch
        {
            "Day" => _date.ToString("d. MMMM yyyy", De),
            "Week" => $"{MondayOf(_date):d. MMM} – {MondayOf(_date).AddDays(6):d. MMM yyyy}",
            "Year" => _date.Year.ToString(De),
            _ => _date.ToString("MMMM yyyy", De),
        };
        _view.Children.Add(_mode switch { "Day" => TimeGrid(_date, 1), "Week" => TimeGrid(MondayOf(_date), 7), "Year" => YearView(), _ => MonthView() });
        BuildSidebar();
        if (direction != 0)
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            _slide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(direction * 70, 0, Motion.Normal) { EasingFunction = ease });
            _view.BeginAnimation(OpacityProperty, new DoubleAnimation(0.3, 1, Motion.Normal) { EasingFunction = ease });
        }
    }

    // ---------------- Seitenleiste ----------------

    private void BuildSidebar()
    {
        _sidebar.Children.Clear();
        var add = new Button { Content = "Neuer Termin", HorizontalAlignment = HorizontalAlignment.Stretch, Style = (Style)FindResource("AccentButton"), Margin = new Thickness(0, 0, 0, 16) };
        add.Click += (_, _) => NewEvent(_date.Add(DefaultTime()));
        _sidebar.Children.Add(add);
        _sidebar.Children.Add(new TextBlock { Text = _date.ToString("MMMM yyyy", De), FontWeight = FontWeights.SemiBold, Margin = new Thickness(2, 0, 0, 6) });
        _sidebar.Children.Add(MiniMonth(new DateTime(_date.Year, _date.Month, 1), 25, d => { _date = d; Render(0); }));
        _sidebar.Children.Add(new TextBlock { Text = "Kalender", Style = (Style)FindResource("CaptionText"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(2, 18, 0, 6) });
        foreach (var (name, color) in CalendarStore.Calendars)
        {
            var check = new CheckBox { Content = name, IsChecked = CalendarStore.IsVisible(name), Margin = new Thickness(0, 3, 0, 3), Foreground = new SolidColorBrush(color) };
            var calendar = name;
            check.Click += (_, _) => CalendarStore.SetVisible(calendar, check.IsChecked == true);
            _sidebar.Children.Add(check);
        }
        var next = CalendarStore.Upcoming(4);
        if (next.Count == 0) return;
        _sidebar.Children.Add(new TextBlock { Text = "Als Nächstes", Style = (Style)FindResource("CaptionText"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(2, 18, 0, 6) });
        foreach (var o in next)
        {
            var row = new StackPanel { Margin = new Thickness(2, 0, 0, 8), Background = Brushes.Transparent, Cursor = Cursors.Hand, Children =
            {
                new TextBlock { Text = o.Event.Title, FontWeight = FontWeights.Medium, TextTrimming = TextTrimming.CharacterEllipsis },
                new TextBlock { Text = o.Start.ToString(o.Event.AllDay ? "ddd, d. MMM" : "ddd, d. MMM · HH:mm", De), Style = (Style)FindResource("CaptionText") },
            } };
            var ev = o.Event;
            row.MouseLeftButtonUp += (_, _) => Edit(ev);
            _sidebar.Children.Add(row);
        }
    }

    private FrameworkElement MiniMonth(DateTime month, double cell, Action<DateTime> pick)
    {
        var grid = new UniformGrid { Columns = 7 };
        foreach (var d in DayNames) grid.Children.Add(new TextBlock { Text = d[..1], FontSize = 10, Opacity = 0.55, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 3) });
        var first = MondayOf(month);
        var marked = CalendarStore.Between(first, first.AddDays(42)).SelectMany(o => DaysOf(o)).ToHashSet();
        for (int i = 0; i < 42; i++)
        {
            var d = first.AddDays(i);
            bool today = d == DateTime.Today, selected = d == _date.Date, inMonth = d.Month == month.Month;
            var text = new TextBlock { Text = d.Day.ToString(De), FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Opacity = inMonth ? 1 : 0.32, FontWeight = marked.Contains(d) ? FontWeights.Bold : FontWeights.Normal };
            var box = new Border { Width = cell - 3, Height = cell - 3, CornerRadius = new CornerRadius((cell - 3) / 2), Background = Brushes.Transparent, Child = text, Cursor = Cursors.Hand };
            if (today) { box.SetResourceReference(Border.BackgroundProperty, "CalendarRedBrush"); text.Foreground = Brushes.White; }
            else if (selected) box.SetResourceReference(Border.BackgroundProperty, "SidebarSelectionBrush");
            box.MouseLeftButtonUp += (_, e) => { e.Handled = true; pick(d); };
            grid.Children.Add(box);
        }
        return grid;
    }

    private static IEnumerable<DateTime> DaysOf(CalendarOccurrence o)
    {
        var end = o.End > o.Start && o.End.TimeOfDay == TimeSpan.Zero ? o.End.AddDays(-1) : o.End;
        for (var d = o.Start.Date; d <= end.Date; d = d.AddDays(1)) yield return d;
    }

    // ---------------- Monat ----------------

    private FrameworkElement MonthView()
    {
        var first = MondayOf(new DateTime(_date.Year, _date.Month, 1));
        var byDay = CalendarStore.Between(first, first.AddDays(42)).SelectMany(o => DaysOf(o).Select(d => (d, o))).ToLookup(x => x.d, x => x.o);
        var grid = new Grid { Margin = new Thickness(12, 0, 12, 12) };
        for (int c = 0; c < 7; c++) grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(26) });
        for (int r = 0; r < 6; r++) grid.RowDefinitions.Add(new RowDefinition());
        for (int c = 0; c < 7; c++)
        {
            var t = new TextBlock { Text = DayNames[c], Style = (Style)FindResource("CaptionText"), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 8, 0) };
            Grid.SetColumn(t, c);
            grid.Children.Add(t);
        }
        for (int i = 0; i < 42; i++)
        {
            var day = first.AddDays(i);
            var cell = DayCell(day, byDay[day].ToList());
            Grid.SetColumn(cell, i % 7);
            Grid.SetRow(cell, i / 7 + 1);
            grid.Children.Add(cell);
        }
        return grid;
    }

    private Border DayCell(DateTime day, List<CalendarOccurrence> events)
    {
        bool inMonth = day.Month == _date.Month, today = day == DateTime.Today;
        var number = new TextBlock { Text = day.Day.ToString(De), FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FontWeight = today ? FontWeights.Bold : FontWeights.Normal, Foreground = today ? Brushes.White : null };
        if (!today) number.SetResourceReference(TextBlock.ForegroundProperty, "LabelPrimaryBrush");
        var badge = new Border { Width = 23, Height = 23, CornerRadius = new CornerRadius(11.5), HorizontalAlignment = HorizontalAlignment.Right, Child = number, Margin = new Thickness(0, 3, 4, 2) };
        if (today) badge.SetResourceReference(Border.BackgroundProperty, "CalendarRedBrush");
        var stack = new StackPanel { Children = { badge } };
        foreach (var o in events.Take(3)) stack.Children.Add(Pill(o));
        if (events.Count > 3) stack.Children.Add(new TextBlock { Text = $"{events.Count - 3} weitere", FontSize = 10, Opacity = 0.65, Margin = new Thickness(6, 0, 0, 0) });
        var cell = new Border { BorderThickness = new Thickness(0, 1, 1, 0), Background = Brushes.Transparent, Child = stack, ClipToBounds = true, Opacity = inMonth ? 1 : 0.42 };
        cell.SetResourceReference(Border.BorderBrushProperty, "SeparatorBrush");
        if (day == _date.Date && !today) cell.SetResourceReference(Border.BackgroundProperty, "HoverFillBrush");
        cell.MouseLeftButtonDown += (_, e) =>
        {
            _date = day;
            if (e.ClickCount >= 2) { e.Handled = true; NewEvent(day.Add(DefaultTime())); }
        };
        cell.MouseLeftButtonUp += (_, _) => { if (_inspector.Width == 0) Render(0); };
        return cell;
    }

    private Border Pill(CalendarOccurrence o)
    {
        var color = CalendarStore.ColorOf(o.Event.Calendar);
        var text = o.Event.AllDay ? o.Event.Title : $"{o.Start:HH:mm} {o.Event.Title}";
        var label = new TextBlock { Text = text, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis };
        if (o.Event.AllDay) label.Foreground = Brushes.White;
        else label.SetResourceReference(TextBlock.ForegroundProperty, "LabelPrimaryBrush");
        var pill = new Border
        {
            CornerRadius = new CornerRadius(4), Margin = new Thickness(3, 0, 3, 2), Padding = new Thickness(5, 1, 4, 1), Cursor = Cursors.Hand,
            Background = new SolidColorBrush(Color.FromArgb(o.Event.AllDay ? (byte)0xD8 : (byte)0x38, color.R, color.G, color.B)),
            Child = label,
        };
        var ev = o.Event;
        pill.MouseLeftButtonDown += (_, e) => e.Handled = true;
        pill.MouseLeftButtonUp += (_, e) => { e.Handled = true; Edit(ev); };
        return pill;
    }

    // ---------------- Tag und Woche ----------------

    private FrameworkElement TimeGrid(DateTime first, int days)
    {
        var occurrences = CalendarStore.Between(first, first.AddDays(days));
        var head = new Grid { Margin = new Thickness(62, 0, 18, 0) };
        var allDay = new Grid { Margin = new Thickness(62, 2, 18, 3) };
        var canvas = new Grid { Height = HourHeight * 24, Margin = new Thickness(0, 0, 0, 12), Background = Brushes.Transparent };
        var columns = new Grid { Margin = new Thickness(62, 0, 0, 0) };
        for (int c = 0; c < days; c++)
        {
            head.ColumnDefinitions.Add(new ColumnDefinition());
            allDay.ColumnDefinitions.Add(new ColumnDefinition());
            columns.ColumnDefinitions.Add(new ColumnDefinition());
            var d = first.AddDays(c);
            bool today = d == DateTime.Today;
            var label = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 5) };
            label.Children.Add(new TextBlock { Text = DayNames[((int)d.DayOfWeek + 6) % 7], Opacity = 0.65, Margin = new Thickness(0, 3, 6, 0) });
            var n = new TextBlock { Text = d.Day.ToString(De), FontSize = 15, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Foreground = today ? Brushes.White : null };
            if (!today) n.SetResourceReference(TextBlock.ForegroundProperty, "LabelPrimaryBrush");
            var badge = new Border { MinWidth = 25, Height = 25, CornerRadius = new CornerRadius(12.5), Child = n };
            if (today) badge.SetResourceReference(Border.BackgroundProperty, "CalendarRedBrush");
            label.Children.Add(badge);
            Grid.SetColumn(label, c);
            head.Children.Add(label);

            var full = new StackPanel();
            foreach (var o in occurrences.Where(o => o.Event.AllDay && DaysOf(o).Contains(d))) full.Children.Add(Pill(o));
            Grid.SetColumn(full, c);
            allDay.Children.Add(full);

            var column = DayColumn(d, occurrences.Where(o => !o.Event.AllDay && DaysOf(o).Contains(d)).ToList());
            Grid.SetColumn(column, c);
            columns.Children.Add(column);
        }
        for (int h = 0; h < 24; h++)
        {
            var line = new Border { Height = 1, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(56, h * HourHeight, 0, 0), IsHitTestVisible = false };
            line.SetResourceReference(Border.BackgroundProperty, "SeparatorBrush");
            canvas.Children.Add(line);
            if (h > 0) canvas.Children.Add(new TextBlock { Text = $"{h:00}:00", FontSize = 10.5, Opacity = 0.5, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(14, h * HourHeight - 7, 0, 0), IsHitTestVisible = false });
        }
        canvas.Children.Add(columns);
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = canvas };
        scroll.Loaded += (_, _) => scroll.ScrollToVerticalOffset(Math.Max(0, (DateTime.Now.Hour - 2) * HourHeight));
        var layout = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(allDay, Dock.Top);
        layout.Children.Add(head);
        layout.Children.Add(allDay);
        layout.Children.Add(scroll);
        return layout;
    }

    private Grid DayColumn(DateTime day, List<CalendarOccurrence> events)
    {
        var column = new Grid { Background = Brushes.Transparent };
        var edge = new Border { BorderThickness = new Thickness(1, 0, 0, 0), IsHitTestVisible = false };
        edge.SetResourceReference(Border.BorderBrushProperty, "SeparatorBrush");
        column.Children.Add(edge);
        column.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount < 2) return;
            int half = (int)Math.Floor(e.GetPosition(column).Y / (HourHeight / 2));
            NewEvent(day.AddMinutes(Math.Clamp(half, 0, 47) * 30));
            e.Handled = true;
        };

        // Überschneidende Termine stehen nebeneinander
        var lanes = new List<DateTime>();
        var placed = new List<(CalendarOccurrence O, int Lane)>();
        foreach (var o in events.OrderBy(o => o.Start))
        {
            int lane = lanes.FindIndex(end => end <= o.Start);
            if (lane < 0) { lane = lanes.Count; lanes.Add(o.End); } else lanes[lane] = o.End;
            placed.Add((o, lane));
        }
        foreach (var (o, lane) in placed)
        {
            var color = CalendarStore.ColorOf(o.Event.Calendar);
            var start = o.Start < day ? day : o.Start;
            var end = o.End > day.AddDays(1) ? day.AddDays(1) : o.End;
            double top = (start - day).TotalHours * HourHeight, height = Math.Max(20, (end - start).TotalHours * HourHeight - 2);
            var box = new Border
            {
                VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left, Height = height, CornerRadius = new CornerRadius(5),
                Background = new SolidColorBrush(Color.FromArgb(0x48, color.R, color.G, color.B)), BorderBrush = new SolidColorBrush(color), BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(5, 2, 4, 2), Cursor = Cursors.Hand, ClipToBounds = true,
                Child = new StackPanel { Children =
                {
                    new TextBlock { Text = o.Event.Title, FontSize = 11.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis },
                    new TextBlock { Text = $"{o.Start:HH:mm}" + (o.Event.Location.Length > 0 ? " · " + o.Event.Location : ""), FontSize = 10, Opacity = 0.75, TextTrimming = TextTrimming.CharacterEllipsis },
                } },
            };
            int count = lanes.Count, index = lane;
            void Fit() { double w = Math.Max(10, column.ActualWidth - 3) / count; box.Width = Math.Max(10, w - 2); box.Margin = new Thickness(2 + index * w, top + 1, 0, 0); }
            column.SizeChanged += (_, _) => Fit();
            box.Margin = new Thickness(2, top + 1, 0, 0);
            var ev = o.Event;
            box.MouseLeftButtonDown += (_, e) => e.Handled = true;
            box.MouseLeftButtonUp += (_, e) => { e.Handled = true; Edit(ev); };
            column.Children.Add(box);
        }
        if (day == DateTime.Today)
        {
            var now = new Border { Height = 2, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, DateTime.Now.TimeOfDay.TotalHours * HourHeight, 0, 0), IsHitTestVisible = false };
            now.SetResourceReference(Border.BackgroundProperty, "CalendarRedBrush");
            column.Children.Add(now);
        }
        return column;
    }

    // ---------------- Jahr ----------------

    private FrameworkElement YearView()
    {
        var grid = new UniformGrid { Columns = 4, Rows = 3, Margin = new Thickness(18, 4, 18, 14) };
        for (int m = 1; m <= 12; m++)
        {
            var month = new DateTime(_date.Year, m, 1);
            var name = new TextBlock { Text = month.ToString("MMMM", De), FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(3, 0, 0, 5), Cursor = Cursors.Hand };
            if (m == DateTime.Today.Month && _date.Year == DateTime.Today.Year) name.SetResourceReference(TextBlock.ForegroundProperty, "CalendarRedBrush");
            name.MouseLeftButtonUp += (_, _) => { _date = month; _mode = "Month"; SelectMode(); Render(0); };
            grid.Children.Add(new StackPanel { Margin = new Thickness(8), Children = { name, MiniMonth(month, 22, d => { _date = d; _mode = "Day"; SelectMode(); Render(0); }) } });
        }
        return grid;
    }

    private void SelectMode()
    {
        var tag = _mode switch { "Day" => "Tag", "Week" => "Woche", "Year" => "Jahr", _ => "Monat" };
        foreach (var r in FindRadios(this)) if ((r.Content as string) == tag) r.IsChecked = true;
    }

    private static IEnumerable<RadioButton> FindRadios(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is RadioButton r) yield return r;
            foreach (var x in FindRadios(c)) yield return x;
        }
    }

    // ---------------- Termin bearbeiten ----------------

    private void NewEvent(DateTime start) =>
        Edit(new CalendarEvent { Start = start, End = start.AddHours(1) }, isNew: true);

    private void Edit(CalendarEvent ev, bool isNew = false)
    {
        TextBox Field(string text, string placeholder = "") => new() { Text = text, Tag = placeholder, Margin = new Thickness(0, 0, 0, 8) };
        TextBlock Caption(string text) => new() { Text = text, Style = (Style)FindResource("CaptionText"), Margin = new Thickness(2, 2, 0, 3) };

        var title = Field(ev.Title); title.FontSize = 16; title.FontWeight = FontWeights.SemiBold;
        var location = Field(ev.Location);
        var allDay = new CheckBox { Style = (Style)FindResource("ToggleSwitch"), IsChecked = ev.AllDay, HorizontalAlignment = HorizontalAlignment.Right };
        var startDate = Field(ev.Start.ToString("dd.MM.yyyy")); var startTime = Field(ev.Start.ToString("HH:mm"));
        var endDate = Field(ev.End.ToString("dd.MM.yyyy")); var endTime = Field(ev.End.ToString("HH:mm"));
        var notes = Field(ev.Notes); notes.AcceptsReturn = true; notes.TextWrapping = TextWrapping.Wrap; notes.MinHeight = 70; notes.VerticalContentAlignment = VerticalAlignment.Top;
        var error = new TextBlock { Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x45, 0x3A)), TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed, Margin = new Thickness(2, 0, 0, 8) };
        string calendar = ev.Calendar; var repeat = ev.Repeat; int reminder = ev.ReminderMinutes;

        FrameworkElement TwoCols(FrameworkElement a, FrameworkElement b)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
            a.Margin = new Thickness(0, 0, 6, 8);
            Grid.SetColumn(b, 1);
            g.Children.Add(a); g.Children.Add(b);
            return g;
        }
        void TimeState() { startTime.IsEnabled = endTime.IsEnabled = allDay.IsChecked != true; }
        allDay.Click += (_, _) => TimeState();
        TimeState();

        void Commit()
        {
            if (!DateTime.TryParseExact(startDate.Text.Trim(), ["d.M.yyyy", "d.M.yy"], De, DateTimeStyles.None, out var sd) || !DateTime.TryParseExact(endDate.Text.Trim(), ["d.M.yyyy", "d.M.yy"], De, DateTimeStyles.None, out var ed))
            { Fail("Bitte das Datum so eingeben: 24.12.2026"); return; }
            bool whole = allDay.IsChecked == true;
            TimeSpan st = TimeSpan.Zero, et = TimeSpan.Zero;
            if (!whole && (!TimeSpan.TryParse(startTime.Text.Trim(), De, out st) || !TimeSpan.TryParse(endTime.Text.Trim(), De, out et)))
            { Fail("Bitte die Uhrzeit so eingeben: 14:30"); return; }
            var s = sd.Add(st); var e = ed.Add(et);
            if (e < s) { Fail("Das Ende liegt vor dem Beginn."); return; }
            ev.Title = title.Text.Trim().Length > 0 ? title.Text.Trim() : "Neuer Termin";
            ev.Location = location.Text.Trim(); ev.Notes = notes.Text; ev.Start = s; ev.End = e; ev.AllDay = whole;
            ev.Calendar = calendar; ev.Repeat = repeat; ev.ReminderMinutes = reminder;
            _date = s.Date;
            CloseInspector();
            CalendarStore.Upcoming(0);
            CalendarStore.Upsert(ev);
        }
        void Fail(string text) { error.Text = text; error.Visibility = Visibility.Visible; }

        var save = new Button { Content = "Sichern", Style = (Style)FindResource("AccentButton"), Margin = new Thickness(0, 0, 6, 0) };
        save.Click += (_, _) => Commit();
        var cancel = new Button { Content = "Abbrechen" };
        cancel.Click += (_, _) => CloseInspector();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 8), Children = { save, cancel } };
        title.KeyDown += (_, e) => { if (e.Key == Key.Enter) Commit(); };

        var panel = new StackPanel { Margin = new Thickness(16, 16, 16, 16), Width = 268 };
        panel.Children.Add(new TextBlock { Text = isNew ? "Neuer Termin" : "Termin", Style = (Style)FindResource("HeadlineText"), Margin = new Thickness(2, 0, 0, 10) });
        panel.Children.Add(Caption("Titel")); panel.Children.Add(title);
        panel.Children.Add(Caption("Ort")); panel.Children.Add(location);
        panel.Children.Add(new DockPanel { Margin = new Thickness(2, 2, 0, 8), Children = { new TextBlock { Text = "Ganztägig", VerticalAlignment = VerticalAlignment.Center }, allDay } });
        panel.Children.Add(Caption("Beginn")); panel.Children.Add(TwoCols(startDate, startTime));
        panel.Children.Add(Caption("Ende")); panel.Children.Add(TwoCols(endDate, endTime));
        panel.Children.Add(Caption("Wiederholen"));
        panel.Children.Add(Picker([("Nie", "None"), ("Täglich", "Daily"), ("Wöchentlich", "Weekly"), ("Monatlich", "Monthly"), ("Jährlich", "Yearly")], ev.Repeat.ToString(), v => repeat = Enum.Parse<CalendarRepeat>(v)));
        panel.Children.Add(Caption("Kalender"));
        panel.Children.Add(Picker(CalendarStore.Calendars.Select(c => (c.Name, c.Name)).ToList(), ev.Calendar, v => calendar = v));
        panel.Children.Add(Caption("Erinnerung"));
        panel.Children.Add(Picker([("Keine", "-1"), ("Zum Beginn", "0"), ("5 Minuten vorher", "5"), ("10 Minuten vorher", "10"), ("30 Minuten vorher", "30"), ("1 Stunde vorher", "60"), ("1 Tag vorher", "1440")], ev.ReminderMinutes.ToString(De), v => reminder = int.Parse(v, De)));
        panel.Children.Add(Caption("Notizen")); panel.Children.Add(notes);
        panel.Children.Add(error);
        panel.Children.Add(buttons);
        if (!isNew)
        {
            var remove = new Button { Content = "Termin löschen", Style = (Style)FindResource("DestructiveButton"), HorizontalAlignment = HorizontalAlignment.Left };
            remove.Click += (_, _) =>
            {
                if (MessageBox.Show(this, $"„{ev.Title}“ wirklich löschen?", "Kalender", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
                CloseInspector();
                CalendarStore.Remove(ev);
            };
            panel.Children.Add(remove);
        }
        var host = new Border { BorderThickness = new Thickness(1, 0, 0, 0), Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = panel } };
        host.SetResourceReference(Border.BorderBrushProperty, "SeparatorBrush");
        _inspector.Child = host;
        _inspector.BeginAnimation(WidthProperty, new DoubleAnimation(300, Motion.Normal) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        Dispatcher.BeginInvoke(() => { title.Focus(); title.SelectAll(); }, DispatcherPriority.Input);
    }

    private FrameworkElement Picker(IReadOnlyList<(string Label, string Value)> options, string selected, Action<string> changed) =>
        new PickerButton(options, selected, changed) { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 8) };

    private void CloseInspector()
    {
        var a = new DoubleAnimation(0, Motion.Fast);
        a.Completed += (_, _) => _inspector.Child = null;
        _inspector.BeginAnimation(WidthProperty, a);
    }
}
