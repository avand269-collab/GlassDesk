using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using GlassDesk.Core;
using GlassDesk.Interop;

namespace GlassDesk.App.Services;

/// <summary>
/// Schwarzer Mauszeiger im Mac-Stil (selbst gezeichnet: schwarzer Pfeil mit weißem Rand).
/// Pfeil, Textcursor und Hand werden erzeugt; für Sonderzeiger (Laden, Größe ändern …)
/// wird das schwarze Windows-Schema benutzt. Das Originalschema wird vorher gesichert.
/// </summary>
public static class CursorTheme
{
    public const string SchemeName = "GlassDesk (Mac-Stil)";
    private static readonly int[] Sizes = [32, 48, 64, 96, 128];
    private const float DrawScale = 0.76f;
    public static string ArrowFile => Path.Combine(Folder, "glassdesk_arrow2.cur");

    public static string Folder => Path.Combine(AppPaths.LocalDir, "cursors");

    public static bool IsActive()
    {
        var current = WindowsSettings.ReadCursors();
        return current.TryGetValue("", out var name) && name == SchemeName
            && current.TryGetValue("Arrow", out var arrow) && arrow.EndsWith("glassdesk_arrow2.cur", StringComparison.OrdinalIgnoreCase);
    }

    public static (bool ok, string message) Apply()
    {
        try
        {
            WindowsStateService.CaptureCursorsIfMissing();
            Directory.CreateDirectory(Folder);
            var arrow = Path.Combine(Folder, "glassdesk_arrow2.cur");
            var beam = Path.Combine(Folder, "glassdesk_beam2.cur");
            var hand = Path.Combine(Folder, "glassdesk_hand2.cur");
            WriteCursor(arrow, DrawArrow, hotX: 2.6, hotY: 2.2);
            WriteCursor(beam, DrawBeam, hotX: 16, hotY: 16);
            WriteCursor(hand, DrawHand, hotX: 12.6, hotY: 2.4);

            string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string W(string f) => Path.Combine(win, "Cursors", f);
            var map = new Dictionary<string, string>
            {
                [""] = SchemeName,
                ["Arrow"] = arrow,
                ["IBeam"] = beam,
                ["Hand"] = hand,
                ["Help"] = W("help_r.cur"),
                ["AppStarting"] = W("wait_r.cur"),
                ["Wait"] = W("busy_r.cur"),
                ["Crosshair"] = W("cross_r.cur"),
                ["NWPen"] = W("pen_r.cur"),
                ["No"] = W("no_r.cur"),
                ["SizeNS"] = W("size4_r.cur"),
                ["SizeWE"] = W("size3_r.cur"),
                ["SizeNWSE"] = W("size2_r.cur"),
                ["SizeNESW"] = W("size1_r.cur"),
                ["SizeAll"] = W("move_r.cur"),
                ["UpArrow"] = W("up_r.cur"),
                ["Pin"] = W("pin_r.cur"),
                ["Person"] = W("person_r.cur"),
                ["Scheme Source"] = "1",
            };
            foreach (var key in map.Keys.ToList())
                if (key is not ("" or "Scheme Source") && !File.Exists(map[key])) map[key] = string.Empty; // fehlt → Windows-Standard
            WindowsSettings.WriteCursors(map);
            Log.Info("Mac-Mauszeiger aktiviert.");
            return (IsActive(), IsActive() ? "Mauszeiger aktiviert." : "Windows hat die Zeiger nicht übernommen.");
        }
        catch (Exception ex)
        {
            Log.Error("Mauszeiger konnten nicht gesetzt werden", ex);
            return (false, ex.Message);
        }
    }

    public static (bool ok, string message) Restore()
    {
        var r = WindowsStateService.Restore(new RestoreOptions
        {
            ShowTaskbar = false, RestoreTaskbarAutoHide = false, RestoreThemeSettings = false,
            RemoveAutostart = false, ResetSettings = false, RestoreCursors = true,
        }).Single();
        return (r.Success, r.Message);
    }

    // ---------------- Zeichnen (Raster 32×32, wird skaliert) ----------------

    private static void DrawArrow(Graphics g, float k)
    {
        PointF[] pts =
        [
            new(2.6f, 2.2f), new(2.6f, 24.4f), new(7.7f, 19.6f), new(11.2f, 27.6f),
            new(14.9f, 26.0f), new(11.5f, 18.4f), new(18.6f, 18.4f),
        ];
        var scaled = pts.Select(p => new PointF(p.X * k, p.Y * k)).ToArray();
        using var path = new GraphicsPath();
        path.AddPolygon(scaled);
        Shadow(g, path, k);
        using (var white = new Pen(Color.White, 2.6f * k) { LineJoin = LineJoin.Round }) g.DrawPath(white, path);
        g.FillPath(Brushes.Black, path);
    }

    private static void DrawBeam(Graphics g, float k)
    {
        using var path = new GraphicsPath();
        // Textcursor mit geschwungenen Enden
        path.AddBezier(11.5f * k, 5f * k, 14f * k, 5f * k, 16f * k, 6f * k, 16f * k, 8f * k);
        path.AddBezier(16f * k, 8f * k, 16f * k, 6f * k, 18f * k, 5f * k, 20.5f * k, 5f * k);
        path.StartFigure();
        path.AddLine(16f * k, 8f * k, 16f * k, 24f * k);
        path.StartFigure();
        path.AddBezier(11.5f * k, 27f * k, 14f * k, 27f * k, 16f * k, 26f * k, 16f * k, 24f * k);
        path.AddBezier(16f * k, 24f * k, 16f * k, 26f * k, 18f * k, 27f * k, 20.5f * k, 27f * k);
        path.StartFigure();
        path.AddLine(13.5f * k, 16f * k, 18.5f * k, 16f * k);
        using (var white = new Pen(Color.White, 4.2f * k) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }) g.DrawPath(white, path);
        using (var black = new Pen(Color.Black, 1.7f * k) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }) g.DrawPath(black, path);
    }

    private static void DrawHand(Graphics g, float k)
    {
        // Zeigehand: weiß gefüllt, schwarze Kontur (wie auf dem Mac)
        RectangleF R(float x, float y, float w, float h) => new(x * k, y * k, w * k, h * k);
        var parts = new List<GraphicsPath>
        {
            Rounded(R(10.4f, 1.6f, 4.6f, 17f), 2.3f * k),          // Zeigefinger
            Rounded(R(14.6f, 10.4f, 4.2f, 9f), 2.1f * k),          // Mittelfinger
            Rounded(R(18.4f, 11.4f, 4.0f, 8.6f), 2.0f * k),        // Ringfinger
            Rounded(R(22.0f, 12.8f, 3.6f, 7.6f), 1.8f * k),        // kleiner Finger
            Rounded(R(9.0f, 15.0f, 16.6f, 13.6f), 5.0f * k),       // Handfläche
        };
        var thumb = new GraphicsPath();
        thumb.AddPolygon(new[] { new PointF(10.6f * k, 18.5f * k), new PointF(6.2f * k, 14.2f * k), new PointF(4.0f * k, 15.8f * k), new PointF(8.6f * k, 25.0f * k), new PointF(11.5f * k, 25.5f * k) });
        parts.Add(thumb);

        using (var outline = new Pen(Color.Black, 2.6f * k) { LineJoin = LineJoin.Round })
            foreach (var p in parts) g.DrawPath(outline, p);
        foreach (var p in parts) g.FillPath(Brushes.White, p);
        using (var crease = new Pen(Color.FromArgb(160, 0, 0, 0), 0.9f * k))
        {
            g.DrawLine(crease, 14.8f * k, 15.5f * k, 14.8f * k, 19f * k);
            g.DrawLine(crease, 18.6f * k, 15.5f * k, 18.6f * k, 19f * k);
            g.DrawLine(crease, 22.2f * k, 16f * k, 22.2f * k, 19f * k);
        }
        foreach (var p in parts) p.Dispose();
    }

    private static GraphicsPath Rounded(RectangleF r, float rad)
    {
        var p = new GraphicsPath();
        float d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    private static void Shadow(Graphics g, GraphicsPath path, float k)
    {
        for (int i = 3; i >= 1; i--)
        {
            using var m = new Matrix();
            m.Translate(0.4f * k, 1.1f * k);
            using var copy = (GraphicsPath)path.Clone();
            copy.Transform(m);
            using var pen = new Pen(Color.FromArgb(22, 0, 0, 0), (2.6f + i * 1.6f) * k) { LineJoin = LineJoin.Round };
            g.DrawPath(pen, copy);
        }
    }

    // ---------------- .cur-Datei schreiben (mehrere Größen, 32 Bit mit Alpha) ----------------

    private static void WriteCursor(string file, Action<Graphics, float> draw, double hotX, double hotY)
    {
        var images = new List<(int size, byte[] data, int hx, int hy)>();
        foreach (int size in Sizes)
        {
            float k = size / 32f * DrawScale; // etwa so groß wie der Mac-Zeiger
            using var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.Clear(Color.Transparent);
                draw(g, k);
            }
            images.Add((size, ToDib(bmp), (int)Math.Round(hotX * k), (int)Math.Round(hotY * k)));
        }

        using var fs = File.Create(file);
        using var w = new BinaryWriter(fs);
        w.Write((ushort)0);           // reserviert
        w.Write((ushort)2);           // Typ: Cursor
        w.Write((ushort)images.Count);
        int offset = 6 + 16 * images.Count;
        foreach (var img in images)
        {
            w.Write((byte)(img.size >= 256 ? 0 : img.size));
            w.Write((byte)(img.size >= 256 ? 0 : img.size));
            w.Write((byte)0); w.Write((byte)0);
            w.Write((ushort)img.hx); w.Write((ushort)img.hy);
            w.Write((uint)img.data.Length);
            w.Write((uint)offset);
            offset += img.data.Length;
        }
        foreach (var img in images) w.Write(img.data);
    }

    private static byte[] ToDib(Bitmap bmp)
    {
        int w = bmp.Width, h = bmp.Height;
        int maskStride = ((w + 31) / 32) * 4;
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms);
        bw.Write(40); bw.Write(w); bw.Write(h * 2);
        bw.Write((ushort)1); bw.Write((ushort)32);
        bw.Write(0); bw.Write(w * h * 4 + maskStride * h);
        bw.Write(0); bw.Write(0); bw.Write(0); bw.Write(0);
        for (int y = h - 1; y >= 0; y--)              // von unten nach oben
            for (int x = 0; x < w; x++)
            {
                var c = bmp.GetPixel(x, y);
                bw.Write(c.B); bw.Write(c.G); bw.Write(c.R); bw.Write(c.A);
            }
        bw.Write(new byte[maskStride * h]);            // AND-Maske leer – Alpha entscheidet
        return ms.ToArray();
    }
}
