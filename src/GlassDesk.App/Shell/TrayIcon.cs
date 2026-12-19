using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;
using GlassDesk.App.Services;

namespace GlassDesk.App.Shell;

/// <summary>Symbol im Infobereich: immer erreichbarer Ausgang und Wiederherstellung.</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly Icon _image;

    public TrayIcon(Action openGallery, Action openRecovery, Action exit)
    {
        _image = CreateIcon();
        var menu = new ContextMenuStrip();
        menu.Items.Add(Loc.T("Design-Galerie öffnen"), null, (_, _) => openGallery());
        menu.Items.Add(Loc.T("Wiederherstellung öffnen …"), null, (_, _) => openRecovery());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Loc.T("GlassDesk beenden"), null, (_, _) => exit());

        _icon = new NotifyIcon
        {
            Icon = _image,
            Text = Loc.T("GlassDesk  (Not-Aus: Strg+Alt+Shift+Q)"),
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.DoubleClick += (_, _) => openGallery();
    }

    /// <summary>Zeichnet dein Logo aus dem Icon-Ordner in Weiß (nur solange die Datei dort liegt).</summary>
    private static bool DrawLogo(Graphics g)
    {
        try
        {
            if (IconService.FindAsset("glassdesk:logo") is not { } path || !path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) return false;
            using var logo = Image.FromFile(path);
            using var white = new ImageAttributes();
            white.SetColorMatrix(new ColorMatrix(new[]
            {
                new float[] { 0, 0, 0, 0, 0 }, new float[] { 0, 0, 0, 0, 0 }, new float[] { 0, 0, 0, 0, 0 },
                new float[] { 0, 0, 0, 1, 0 }, new float[] { 1, 1, 1, 0, 1 },
            }));
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(logo, new Rectangle(6, 5, 20, 20), 0, 0, logo.Width, logo.Height, GraphicsUnit.Pixel, white);
            return true;
        }
        catch (Exception) { return false; }
    }

    /// <summary>Blaues abgerundetes Quadrat mit Glanz – wird gezeichnet, damit keine Datei nötig ist.</summary>
    private static Icon CreateIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var path = new GraphicsPath();
            const int r = 9;
            path.AddArc(1, 1, r * 2, r * 2, 180, 90);
            path.AddArc(31 - r * 2, 1, r * 2, r * 2, 270, 90);
            path.AddArc(31 - r * 2, 31 - r * 2, r * 2, r * 2, 0, 90);
            path.AddArc(1, 31 - r * 2, r * 2, r * 2, 90, 90);
            path.CloseFigure();
            using var fill = new LinearGradientBrush(new Rectangle(0, 0, 32, 32), Color.FromArgb(255, 64, 156, 255), Color.FromArgb(255, 20, 70, 220), 90f);
            g.FillPath(fill, path);
            if (!DrawLogo(g))
            {
                using var shine = new SolidBrush(Color.FromArgb(200, 255, 255, 255));
                g.FillEllipse(shine, 9, 9, 14, 14);
            }
        }
        var handle = bmp.GetHicon();
        return Icon.FromHandle(handle);
    }

    public void ShowBalloon(string title, string text) => _icon.ShowBalloonTip(6000, title, text, ToolTipIcon.Info);

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _image.Dispose();
    }
}
