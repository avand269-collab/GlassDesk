using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace GlassDesk.Setup;

/// <summary>
/// Ein Fenster für die ganze Installation, im Stil von GlassDesk: dunkel, runde Knöpfe, klare Schritte.
/// Sprache → Willkommen + PC/Laptop → Fortschritt → Fertig.
/// </summary>
internal sealed class SetupWizard : Form
{
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint hwnd, int attr, ref int value, int size);

    private static readonly Color Bg = Color.FromArgb(30, 30, 34);
    private static readonly Color Card = Color.FromArgb(44, 44, 50);
    private static readonly Color CardHot = Color.FromArgb(56, 56, 64);
    private static readonly Color Accent = Color.FromArgb(10, 132, 255);
    private static readonly Color Text1 = Color.FromArgb(245, 245, 247);
    private static readonly Color Text2 = Color.FromArgb(160, 160, 168);

    private readonly Panel _page = new() { Dock = DockStyle.Fill, BackColor = Bg };
    private string _lang = "de";
    private string _device = HasBattery() ? "Laptop" : "PC";
    private Texts T => Texts.For(_lang);
    private string? _installed;

    public int ExitCode { get; private set; }

    public SetupWizard()
    {
        Text = "GlassDesk Setup";
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        ClientSize = new Size(560, 420);
        BackColor = Bg;
        ForeColor = Text1;
        Font = new Font("Segoe UI", 10f);
        AutoScaleMode = AutoScaleMode.Dpi;
        Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        Controls.Add(_page);
        LanguagePage();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // Dunkle Titelleiste und runde Fensterecken wie bei Windows 11
        int dark = 1, round = 2;
        DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
        DwmSetWindowAttribute(Handle, 33, ref round, sizeof(int));
    }

    private static bool HasBattery()
    {
        try { return !SystemInformation.PowerStatus.BatteryChargeStatus.HasFlag(BatteryChargeStatus.NoSystemBattery); }
        catch { return false; }
    }

    // ---------------- Seiten ----------------

    private void LanguagePage()
    {
        Clear();
        AddLogo(40);
        var name = AddLabel("GlassDesk", 22, FontStyle.Bold, Text1, 40 + 92);
        // Unter den Titel setzen – bei hoher Bildschirmskalierung ist die Schrift größer
        AddLabel("Sprache wählen  ·  Choose your language", 11, FontStyle.Regular, Text2, name.Bottom + 2);
        var de = PillButton("Deutsch", primary: true);
        var en = PillButton("English", primary: false);
        de.Bounds = new Rectangle(ClientSize.Width / 2 - 170, 250, 160, 44);
        en.Bounds = new Rectangle(ClientSize.Width / 2 + 10, 250, 160, 44);
        de.Click += (_, _) => { _lang = "de"; WelcomePage(); };
        en.Click += (_, _) => { _lang = "en"; WelcomePage(); };
        _page.Controls.Add(de);
        _page.Controls.Add(en);
        AcceptButton = de;
    }

    private void WelcomePage()
    {
        Clear();
        if (!Program.HasDesktopRuntime()) { RuntimePage(); return; }
        AddLabel(T.Welcome, 18, FontStyle.Bold, Text1, 24);
        var intro = AddLabel(T.Intro, 9.5f, FontStyle.Regular, Text2, 62);
        intro.Height = 92;
        AddLabel(T.Device, 11, FontStyle.Bold, Text1, 164);

        var pc = DeviceCard("\uE7F4", T.Pc, T.PcSub, "PC");
        var laptop = DeviceCard("\uE7F8", T.Laptop, T.LaptopSub, "Laptop");
        pc.Bounds = new Rectangle(28, 194, 244, 92);
        laptop.Bounds = new Rectangle(288, 194, 244, 92);
        _page.Controls.Add(pc);
        _page.Controls.Add(laptop);
        var hint = AddLabel(T.DeviceHint, 8.5f, FontStyle.Regular, Text2, 294);
        hint.Height = 40;

        var back = PillButton(T.Back, primary: false);
        back.Bounds = new Rectangle(28, 352, 120, 40);
        back.Click += (_, _) => LanguagePage();
        var install = PillButton(_lang == "en" ? "Continue" : "Weiter", primary: true);
        install.Bounds = new Rectangle(ClientSize.Width - 28 - 170, 352, 170, 40);
        install.Click += (_, _) => TermsPage();
        _page.Controls.Add(back);
        _page.Controls.Add(install);
        AcceptButton = install;
    }

    /// <summary>Nutzungsbedingungen: Installieren geht erst, wenn das Häkchen gesetzt ist.</summary>
    private void TermsPage()
    {
        Clear();
        bool en = _lang == "en";
        AddLabel(en ? "Terms of use" : "Nutzungsbedingungen", 16, FontStyle.Bold, Text1, 18);
        var box = new TextBox
        {
            Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None,
            BackColor = Card, ForeColor = Text1, Font = new Font("Segoe UI", 9f),
            Bounds = new Rectangle(28, 62, ClientSize.Width - 56, 226), Text = TermsText(en).Replace("\r\n", "\n").Replace("\n", "\r\n"), TabStop = false,
        };
        _page.Controls.Add(box);
        var check = new CheckBox
        {
            Text = en ? "I have read the terms of use and accept them." : "Ich habe die Nutzungsbedingungen gelesen und stimme zu.",
            ForeColor = Text1, BackColor = Bg, Bounds = new Rectangle(28, 300, ClientSize.Width - 56, 30), Font = new Font("Segoe UI", 9.5f),
        };
        _page.Controls.Add(check);
        var decline = PillButton(en ? "Decline" : "Ablehnen", primary: false);
        decline.Bounds = new Rectangle(28, 352, 140, 40);
        decline.Click += (_, _) => { ExitCode = 0; Close(); };
        var install = PillButton(T.Install, primary: true);
        install.Bounds = new Rectangle(ClientSize.Width - 28 - 170, 352, 170, 40);
        install.Enabled = false;
        install.Click += (_, _) => { if (check.Checked) InstallPage(); };
        check.CheckedChanged += (_, _) => { install.Enabled = check.Checked; install.Invalidate(); };
        _page.Controls.Add(decline);
        _page.Controls.Add(install);
        BeginInvoke(() => check.Focus());
    }

    private static string TermsText(bool en)
    {
        using var s = typeof(SetupWizard).Assembly.GetManifestResourceStream(en ? "Terms.txt" : "Nutzungsbedingungen.txt");
        return s is null ? "" : new StreamReader(s).ReadToEnd();
    }

    private void RuntimePage()
    {
        AddLabel("GlassDesk", 18, FontStyle.Bold, Text1, 24);
        var text = AddLabel(T.NoRuntime, 10.5f, FontStyle.Regular, Text2, 70);
        text.Height = 80;
        var dl = PillButton(T.Download, primary: true);
        dl.Bounds = new Rectangle(28, 352, 220, 40);
        dl.Click += (_, _) => Process.Start(new ProcessStartInfo("https://dotnet.microsoft.com/download/dotnet/10.0") { UseShellExecute = true })?.Dispose();
        var close = PillButton(T.Close, primary: false);
        close.Bounds = new Rectangle(ClientSize.Width - 28 - 140, 352, 140, 40);
        close.Click += (_, _) => { ExitCode = 1; Close(); };
        _page.Controls.Add(dl);
        _page.Controls.Add(close);
        ExitCode = 1;
    }

    private async void InstallPage()
    {
        Clear();
        AddLogo(60);
        AddLabel(T.Installing, 16, FontStyle.Bold, Text1, 160);
        var step = AddLabel("", 10, FontStyle.Regular, Text2, 196);
        var bar = new ProgressBar { Style = ProgressBarStyle.Marquee, MarqueeAnimationSpeed = 25, Bounds = new Rectangle(80, 240, ClientSize.Width - 160, 6) };
        _page.Controls.Add(bar);
        ControlBox = false;
        try
        {
            var lang = _lang;
            var device = _device;
            _installed = await Task.Run(() => Program.Install(lang, device, s => BeginInvoke(() => step.Text = s)));
            ControlBox = true;
            DonePage();
        }
        catch (Exception ex)
        {
            ControlBox = true;
            Clear();
            AddLabel(T.Failed, 14, FontStyle.Bold, Text1, 40);
            var msg = AddLabel(ex.Message, 10, FontStyle.Regular, Text2, 80);
            msg.Height = 160;
            var close = PillButton(T.Close, primary: true);
            close.Bounds = new Rectangle(ClientSize.Width - 28 - 140, 352, 140, 40);
            close.Click += (_, _) => Close();
            _page.Controls.Add(close);
            ExitCode = 1;
        }
    }

    private void DonePage()
    {
        Clear();
        AddLogo(52);
        AddLabel("✓  " + T.Done, 17, FontStyle.Bold, Text1, 152);
        var sub = AddLabel(T.DoneSub, 9.5f, FontStyle.Regular, Text2, 190);
        sub.Height = 44;
        sub.TextAlign = ContentAlignment.TopCenter;
        AddLabel(_lang == "en" ? "Emergency exit: Ctrl+Alt+Shift+Q" : "Not-Aus: Strg+Alt+Shift+Q", 9, FontStyle.Regular, Text2, 240);
        var start = PillButton(T.Start, primary: true);
        start.Bounds = new Rectangle(ClientSize.Width / 2 - 170, 300, 180, 42);
        start.Click += (_, _) =>
        {
            if (_installed is not null)
                Process.Start(new ProcessStartInfo(Path.Combine(_installed, "GlassDesk.exe")) { UseShellExecute = true, WorkingDirectory = _installed })?.Dispose();
            Close();
        };
        var close = PillButton(T.Close, primary: false);
        close.Bounds = new Rectangle(ClientSize.Width / 2 + 20, 300, 150, 42);
        close.Click += (_, _) => Close();
        _page.Controls.Add(start);
        _page.Controls.Add(close);
        AcceptButton = start;
    }

    // ---------------- Bausteine ----------------

    private void Clear()
    {
        foreach (Control c in _page.Controls.Cast<Control>().ToList()) c.Dispose();
        _page.Controls.Clear();
        AcceptButton = null;
    }

    private Label AddLabel(string text, float size, FontStyle style, Color color, int top)
    {
        var l = new Label
        {
            Text = text, Font = new Font("Segoe UI", size, style), ForeColor = color, BackColor = Color.Transparent,
            Bounds = new Rectangle(28, top, ClientSize.Width - 56, (int)(size * 2.4)), TextAlign = ContentAlignment.TopCenter,
        };
        if (top > 50 && size < 12 && text.Length > 60) l.TextAlign = ContentAlignment.TopLeft;
        l.Height = Math.Max(l.Height, l.Font.Height + 6);
        _page.Controls.Add(l);
        return l;
    }

    private void AddLogo(int top)
    {
        var box = new PictureBox { Bounds = new Rectangle(ClientSize.Width / 2 - 40, top, 80, 80), SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Transparent };
        try { box.Image = new Icon(Icon!, 256, 256).ToBitmap(); } catch { }
        _page.Controls.Add(box);
    }

    private Button PillButton(string text, bool primary)
    {
        var b = new RoundButton { Text = text, Fill = primary ? Accent : Card, Hot = primary ? Color.FromArgb(40, 150, 255) : CardHot, ForeColor = Color.White, Font = new Font("Segoe UI Semibold", 10f) };
        return b;
    }

    private Control DeviceCard(string glyph, string title, string sub, string value)
    {
        var card = new RoundButton { Fill = Card, Hot = CardHot, Radius = 14, Selected = _device == value, Accent = Accent, TextAlign = ContentAlignment.MiddleLeft };
        card.Glyph = glyph;
        card.Title = title;
        card.Sub = sub;
        card.Click += (_, _) =>
        {
            _device = value;
            foreach (var other in _page.Controls.OfType<RoundButton>().Where(r => r.Glyph is not null)) other.Selected = ReferenceEquals(other, card);
            _page.Invalidate(true);
        };
        return card;
    }
}

/// <summary>Runder Knopf bzw. Auswahlkarte, selbst gezeichnet.</summary>
[System.ComponentModel.DesignerCategory("Code")]
internal sealed class RoundButton : Button
{
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Color Fill { get; set; }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Color Hot { get; set; }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Color Accent { get; set; } = Color.FromArgb(10, 132, 255);
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int Radius { get; set; } = 20;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Selected { get; set; }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string? Glyph { get; set; }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string? Title { get; set; }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string? Sub { get; set; }
    private bool _hot;

    public RoundButton()
    {
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        Cursor = Cursors.Hand;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
    }

    protected override void OnMouseEnter(EventArgs e) { _hot = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hot = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        g.Clear(Parent?.BackColor ?? Color.Black);
        var r = new Rectangle(1, 1, Width - 3, Height - 3);
        using var path = Rounded(r, Math.Min(Radius, Height / 2));
        using (var fill = new SolidBrush(!Enabled ? Color.FromArgb(60, 60, 66) : _hot ? Hot : Fill)) g.FillPath(fill, path);
        if (Selected) using (var pen = new Pen(Accent, 2.4f)) g.DrawPath(pen, path);

        if (Title is null)
        {
            TextRenderer.DrawText(g, Text, Font, r, Enabled ? ForeColor : Color.FromArgb(130, 130, 138), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            return;
        }
        using var glyphFont = new Font("Segoe Fluent Icons", 22f);
        using var titleFont = new Font("Segoe UI Semibold", 11.5f);
        using var subFont = new Font("Segoe UI", 8.5f);
        TextRenderer.DrawText(g, Glyph, glyphFont, new Rectangle(14, 0, 44, Height), Selected ? Accent : Color.White, TextFormatFlags.VerticalCenter);
        TextRenderer.DrawText(g, Title, titleFont, new Rectangle(62, 16, Width - 72, 26), Color.White, TextFormatFlags.Left);
        TextRenderer.DrawText(g, Sub, subFont, new Rectangle(62, 44, Width - 72, Height - 50), Color.FromArgb(170, 170, 178), TextFormatFlags.Left | TextFormatFlags.WordBreak);
    }

    private static GraphicsPath Rounded(Rectangle r, int radius)
    {
        int d = radius * 2;
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}
