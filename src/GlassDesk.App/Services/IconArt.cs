using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;

namespace GlassDesk.App.Services;

/// <summary>
/// Eigene Symbole im macOS-Stil (selbst gezeichnet, keine Apple-Grafiken):
/// abgerundete "Squircle"-Kacheln, blaue Ordner, Dokumentseiten, Glas-Papierkorb.
/// Alle Methoden sind threadsicher, solange sie auf einem STA-Thread laufen.
/// </summary>
public static class IconArt
{
    public const int Px = 256;
    private const double Body = 0.86; // Anteil der Kachel an der Leinwand (macOS-Raster: 824/1024)

    private static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    private static SolidColorBrush B(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    private static LinearGradientBrush V(Color top, Color bottom)
    {
        var b = new LinearGradientBrush(top, bottom, new Point(0, 0), new Point(0, 1));
        b.Freeze();
        return b;
    }

    /// <summary>Superellipse (n≈5) – die weiche "kontinuierliche" Ecke von macOS-Symbolen.</summary>
    public static Geometry Squircle(Rect r, double n = 5)
    {
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            double cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2, a = r.Width / 2, b = r.Height / 2;
            const int steps = 180;
            for (int i = 0; i <= steps; i++)
            {
                double t = i * 2 * Math.PI / steps;
                double ct = Math.Cos(t), st = Math.Sin(t);
                double x = cx + a * Math.Sign(ct) * Math.Pow(Math.Abs(ct), 2 / n);
                double y = cy + b * Math.Sign(st) * Math.Pow(Math.Abs(st), 2 / n);
                if (i == 0) ctx.BeginFigure(new Point(x, y), true, true);
                else ctx.LineTo(new Point(x, y), true, false);
            }
        }
        g.Freeze();
        return g;
    }

    private static Rect BodyRect()
    {
        double s = Px * Body, o = (Px - s) / 2;
        return new Rect(o, o, s, s);
    }

    private static BitmapSource Render(Action<DrawingContext> draw, bool shadow = true)
    {
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen()) draw(dc);
        if (shadow) dv.Effect = new DropShadowEffect { BlurRadius = 14, ShadowDepth = 5, Direction = 270, Opacity = 0.32, Color = Colors.Black };
        // Gezeichnet wird im 256er-Raster, gespeichert in 128 Pixeln (ein Viertel des Speichers).
        dv.Transform = new ScaleTransform(0.5, 0.5);
        var rtb = new RenderTargetBitmap(Px / 2, Px / 2, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        rtb.Freeze();
        return rtb;
    }

    /// <summary>Glanz oben und feine Kante – macht aus einer Fläche eine "Glas"-Kachel.</summary>
    private static void Gloss(DrawingContext dc, Geometry shape, Rect r)
    {
        var sheen = new LinearGradientBrush(Color.FromArgb(0x55, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), new Point(0, 0), new Point(0, 0.55));
        sheen.Freeze();
        dc.DrawGeometry(sheen, null, shape);
        var edge = new LinearGradientBrush(Color.FromArgb(0x99, 255, 255, 255), Color.FromArgb(0x22, 255, 255, 255), new Point(0, 0), new Point(0.6, 1));
        edge.Freeze();
        dc.DrawGeometry(null, new Pen(edge, 2.2), shape);
    }

    // ---------------- Programme ----------------

    /// <summary>Programmsymbol ohne Kachel und ohne Rahmen – nur das Logo.</summary>
    /// <summary>"Original", "Angepasst" oder "Kacheln" – aus den Dock-Einstellungen.</summary>
    public static string Style { get; set; } = "Angepasst";

    public static BitmapSource AppIcon(ImageSource inner)
    {
        if (Style == "Original")
            return Render(dc =>
            {
                double s = Px * 0.86, o = (Px - s) / 2;
                var g = new DrawingGroup();
                RenderOptions.SetBitmapScalingMode(g, BitmapScalingMode.HighQuality);
                using (var gdc = g.Open()) gdc.DrawImage(inner, new Rect(o, o, s, s));
                dc.DrawDrawing(g);
            });
        if (inner is BitmapSource bs) inner = TrimTransparent(bs);
        bool squareTile = inner is BitmapSource tile && IsSquareTile(tile);
        if (Style == "Kacheln" && !squareTile)
            return Render(dc =>
            {
                // Logo mittig auf eine helle macOS-Kachel setzen
                double s = Px * 0.86, o = (Px - s) / 2;
                var plate = new LinearGradientBrush(Color.FromRgb(0xFF, 0xFF, 0xFF), Color.FromRgb(0xE4, 0xE6, 0xEB), 90);
                dc.DrawGeometry(plate, new Pen(new SolidColorBrush(Color.FromArgb(0x30, 0, 0, 0)), Px / 256.0), Squircle(new Rect(o, o, s, s)));
                double l = s * 0.64, lo = (Px - l) / 2;
                var g = new DrawingGroup();
                RenderOptions.SetBitmapScalingMode(g, BitmapScalingMode.HighQuality);
                using (var gdc = g.Open()) gdc.DrawImage(inner, new Rect(lo, lo, l, l));
                dc.DrawDrawing(g);
            });
        return Render(dc =>
        {
            double s = Px * 0.86, o = (Px - s) / 2;
            var group = new DrawingGroup();
            RenderOptions.SetBitmapScalingMode(group, BitmapScalingMode.HighQuality);
            using (var gdc = group.Open()) gdc.DrawImage(inner, new Rect(o, o, s, s));
            if (squareTile) dc.PushClip(Squircle(new Rect(o, o, s, s)));
            dc.DrawDrawing(group);
            if (squareTile) dc.Pop();
        });
    }

    /// <summary>
    /// App-Symbol aus einer Bilddatei. Viele heruntergeladene Icons haben schwarze Ecken statt
    /// Transparenz: Dann wird das Symbol erkannt und sauber auf die macOS-Form zugeschnitten.
    /// </summary>
    public static BitmapSource MaskIcon(BitmapSource src)
    {
        var bmp = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
        int w = bmp.PixelWidth, h = bmp.PixelHeight, stride = w * 4;
        var px = new byte[stride * h];
        bmp.CopyPixels(px, stride, 0);
        int Lum(int x, int y) { int i = y * stride + x * 4; return (px[i] + px[i + 1] + px[i + 2]) / 3; }
        bool Alpha(int x, int y) => px[y * stride + x * 4 + 3] > 32;
        if (!Alpha(2, 2) || Lum(2, 2) > 30) return AppIcon(src);

        const int limit = 14;
        int l = 0, r = w - 1, t = 0, b = h - 1, midX = w / 2, midY = h / 2;
        while (l < midX && Lum(l, midY) < limit) l++;
        while (r > midX && Lum(r, midY) < limit) r--;
        while (t < midY && Lum(midX, t) < limit) t++;
        while (b > midY && Lum(midX, b) < limit) b--;
        if (r - l < w / 2 || b - t < h / 2) return AppIcon(src);

        return Render(dc =>
        {
            double s = Px * 0.86, o = (Px - s) / 2;
            var target = new Rect(o, o, s, s);
            double sx = s / (r - l + 1), sy = s / (b - t + 1);
            var group = new DrawingGroup();
            RenderOptions.SetBitmapScalingMode(group, BitmapScalingMode.HighQuality);
            using (var gdc = group.Open()) gdc.DrawImage(src, new Rect(o - l * sx, o - t * sy, w * sx, h * sy));
            dc.PushClip(Squircle(target));
            dc.DrawDrawing(group);
            dc.Pop();
        });
    }

    /// <summary>Die GlassDesk-App: blaue Kachel mit dem Logo aus dem Icon-Ordner.</summary>
    public static BitmapSource GlassDesk(ImageSource? logo) => Render(dc =>
    {
        var r = BodyRect();
        var shape = Squircle(r);
        dc.DrawGeometry(V(C("#FF6ED3FF"), C("#FF1663E6")), null, shape);
        var c = new Point(r.X + r.Width / 2, r.Y + r.Height / 2);
        if (logo is not null)
        {
            double s = r.Width * 0.56;
            var area = new Rect(c.X - s / 2, c.Y - s / 2, s, s);
            var mask = new ImageBrush(logo) { Stretch = Stretch.Uniform };
            mask.Freeze();
            dc.PushOpacityMask(mask);
            dc.DrawRectangle(B(Colors.White), null, area);
            dc.Pop();
        }
        else dc.DrawEllipse(B(Color.FromArgb(0xF5, 255, 255, 255)), null, c, r.Width * 0.23, r.Width * 0.23);
        Gloss(dc, shape, r);
    });

    /// <summary>Kalender-App: roter Kopf mit Monat und das heutige Datum.</summary>
    public static BitmapSource Calendar(DateTime day) => Render(dc =>
    {
        var r = BodyRect();
        var shape = Squircle(r);
        dc.DrawGeometry(V(C("#FFFFFFFF"), C("#FFF1F1F4")), null, shape);
        dc.PushClip(shape);
        dc.DrawRectangle(V(C("#FFFF5A52"), C("#FFE8332A")), null, new Rect(r.X, r.Y, r.Width, r.Height * 0.27));
        dc.Pop();
        var de = Loc.Culture;
        var month = Text(day.ToString("MMM", de).TrimEnd('.').ToUpper(de), r.Width * 0.135, Brushes.White, FontWeights.Bold);
        dc.DrawText(month, new Point(r.X + (r.Width - month.Width) / 2, r.Y + r.Height * 0.135 - month.Height / 2));
        var number = Text(day.Day.ToString(de), r.Width * 0.5, B(C("#FF2B2B30")), FontWeights.Normal);
        dc.DrawText(number, new Point(r.X + (r.Width - number.Width) / 2, r.Y + r.Height * 0.635 - number.Height / 2));
    });

    /// <summary>Start-Taste im Dock.</summary>
    public static BitmapSource StartButton() => Render(dc =>
    {
        var r = BodyRect();
        var shape = Squircle(r);
        dc.DrawGeometry(V(C("#FF4C5566"), C("#FF232833")), null, shape);
        double s = r.Width * 0.2, g = r.Width * 0.035, x = r.X + r.Width / 2 - s - g / 2, y = r.Y + r.Height / 2 - s - g / 2;
        var white = V(C("#FFFFFFFF"), C("#FFD5E6FF"));
        dc.DrawRoundedRectangle(white, null, new Rect(x, y, s, s), 5, 5);
        dc.DrawRoundedRectangle(white, null, new Rect(x + s + g, y, s, s), 5, 5);
        dc.DrawRoundedRectangle(white, null, new Rect(x, y + s + g, s, s), 5, 5);
        dc.DrawRoundedRectangle(white, null, new Rect(x + s + g, y + s + g, s, s), 5, 5);
        Gloss(dc, shape, r);
    });

    /// <summary>Festplatte oder USB-Stick im Mac-Stil.</summary>
    public static BitmapSource Drive(bool removable) => Render(dc =>
    {
        var body = new Rect(Px * 0.1, Px * (removable ? 0.3 : 0.26), Px * 0.8, Px * (removable ? 0.4 : 0.48));
        dc.DrawRoundedRectangle(V(C("#FFF2F3F6"), C("#FFB4B9C3")), new Pen(B(Color.FromArgb(0x40, 0, 0, 0)), 1.5), body, 18, 18);
        dc.DrawRectangle(B(Color.FromArgb(0x26, 0, 0, 0)), null, new Rect(body.X + 8, body.Y + body.Height * 0.62, body.Width - 16, 2));
        dc.DrawEllipse(B(C(removable ? "#FFFF9F0A" : "#FF30D158")), null, new Point(body.Right - 24, body.Bottom - body.Height * 0.2), 6, 6);
        if (removable) dc.DrawRoundedRectangle(V(C("#FFD8DBE1"), C("#FF9EA3AD")), null, new Rect(body.Right - 2, body.Y + body.Height * 0.25, Px * 0.08, body.Height * 0.5), 4, 4);
    });

    /// <summary>Farbige Kachel mit weißem Symbol (für eigene Apps wie Finder oder Einstellungen).</summary>
    public static BitmapSource GlyphTile(string glyph, Color top, Color bottom, Color glyphColor, double glyphScale = 0.52)
    {
        return Render(dc =>
        {
            var r = BodyRect();
            var shape = Squircle(r);
            dc.DrawGeometry(V(top, bottom), null, shape);
            DrawGlyph(dc, glyph, r, glyphScale, B(glyphColor), shadow: true);
            Gloss(dc, shape, r);
        });
    }

    /// <summary>Finder-Symbol (eigenes Design): blauer Verlauf, weißes Ordnersymbol mit Glas.</summary>
    public static BitmapSource Finder() => Render(dc =>
    {
        var r = BodyRect();
        var shape = Squircle(r);
        dc.DrawGeometry(V(C("#FF6ED3FF"), C("#FF1663E6")), null, shape);
        // diagonaler heller Lichtstreifen
        var band = new LinearGradientBrush(Color.FromArgb(0x40, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), new Point(0, 0), new Point(1, 1));
        band.Freeze();
        dc.PushClip(shape);
        dc.DrawRectangle(band, null, new Rect(r.X, r.Y, r.Width / 2, r.Height));
        dc.Pop();
        DrawFolderShape(dc, new Rect(r.X + r.Width * 0.2, r.Y + r.Height * 0.26, r.Width * 0.6, r.Height * 0.5),
            V(C("#FFFFFFFF"), C("#FFDCEBFF")), B(Color.FromArgb(0xE6, 0xF2, 0xF8, 0xFF)));
        Gloss(dc, shape, r);
    });

    /// <summary>Systemeinstellungen: metallisch graue Kachel mit Zahnrad.</summary>
    public static BitmapSource Settings() => Render(dc =>
    {
        var r = BodyRect();
        var shape = Squircle(r);
        dc.DrawGeometry(V(C("#FF9DA3AE"), C("#FF4B505A")), null, shape);
        var ring = new RadialGradientBrush(C("#FFEDEEF0"), C("#FFB4B8C0"));
        ring.Freeze();
        dc.DrawEllipse(ring, new Pen(B(Color.FromArgb(0x55, 0, 0, 0)), 2), new Point(r.X + r.Width / 2, r.Y + r.Height / 2), r.Width * 0.36, r.Width * 0.36);
        DrawGlyph(dc, "", r, 0.56, B(C("#FF3C4048")), shadow: false);
        Gloss(dc, shape, r);
    });

    // ---------------- Ordner ----------------

    private static readonly Dictionary<string, string> FolderGlyphs = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Downloads"] = "", ["Dokumente"] = "", ["Documents"] = "", ["Bilder"] = "", ["Pictures"] = "",
        ["Images"] = "", ["Musik"] = "", ["Music"] = "", ["Videos"] = "", ["Desktop"] = "",
        ["Schreibtisch"] = "", ["OneDrive"] = "", ["Programme"] = "", ["Applications"] = "",
    };

    /// <summary>macOS-typischer hellblauer Ordner; bekannte Ordner bekommen ein eingeprägtes Symbol.</summary>
    public static BitmapSource Folder(string? name = null) => Render(dc =>
    {
        var r = new Rect(Px * 0.08, Px * 0.17, Px * 0.84, Px * 0.68);
        DrawFolderShape(dc, r, V(C("#FF8FD0FB"), C("#FF4FA7EC")), V(C("#FF5BB2F0"), C("#FF3D93DE")));
        if (name is not null && FolderGlyphs.TryGetValue(name, out var glyph))
            DrawGlyph(dc, glyph, new Rect(r.X, r.Y + r.Height * 0.18, r.Width, r.Height * 0.82), 0.42, B(Color.FromArgb(0x8C, 0x1D, 0x6F, 0xC0)), shadow: false);
    }, shadow: true);

    private static void DrawFolderShape(DrawingContext dc, Rect r, Brush front, Brush back)
    {
        double rad = r.Width * 0.06;
        // Rückwand mit Reiter
        var tab = new StreamGeometry();
        using (var ctx = tab.Open())
        {
            double tw = r.Width * 0.36, th = r.Height * 0.14;
            ctx.BeginFigure(new Point(r.X + rad, r.Y), true, true);
            ctx.LineTo(new Point(r.X + tw - rad, r.Y), true, false);
            ctx.QuadraticBezierTo(new Point(r.X + tw, r.Y), new Point(r.X + tw + th * 0.6, r.Y + th), true, false);
            ctx.LineTo(new Point(r.Right - rad, r.Y + th), true, false);
            ctx.QuadraticBezierTo(new Point(r.Right, r.Y + th), new Point(r.Right, r.Y + th + rad), true, false);
            ctx.LineTo(new Point(r.Right, r.Bottom - rad), true, false);
            ctx.QuadraticBezierTo(new Point(r.Right, r.Bottom), new Point(r.Right - rad, r.Bottom), true, false);
            ctx.LineTo(new Point(r.X + rad, r.Bottom), true, false);
            ctx.QuadraticBezierTo(new Point(r.X, r.Bottom), new Point(r.X, r.Bottom - rad), true, false);
            ctx.LineTo(new Point(r.X, r.Y + rad), true, false);
            ctx.QuadraticBezierTo(new Point(r.X, r.Y), new Point(r.X + rad, r.Y), true, false);
        }
        tab.Freeze();
        dc.DrawGeometry(back, null, tab);
        // Vorderseite
        var frontRect = new Rect(r.X, r.Y + r.Height * 0.22, r.Width, r.Height * 0.78);
        dc.DrawRoundedRectangle(front, null, frontRect, rad, rad);
        var hl = new LinearGradientBrush(Color.FromArgb(0x70, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), new Point(0, 0), new Point(0, 0.25));
        hl.Freeze();
        dc.DrawRoundedRectangle(hl, null, frontRect, rad, rad);
    }

    // ---------------- Dokumente ----------------

    private static readonly Dictionary<string, string> DocColors = new(StringComparer.OrdinalIgnoreCase)
    {
        ["pdf"] = "#FFE5483C", ["doc"] = "#FF2B6BD8", ["docx"] = "#FF2B6BD8", ["xls"] = "#FF1F9D55", ["xlsx"] = "#FF1F9D55", ["csv"] = "#FF1F9D55",
        ["ppt"] = "#FFE0702A", ["pptx"] = "#FFE0702A", ["zip"] = "#FF8E8E93", ["rar"] = "#FF8E8E93", ["7z"] = "#FF8E8E93",
        ["txt"] = "#FF6E6E73", ["md"] = "#FF6E6E73", ["html"] = "#FFE07B2A", ["py"] = "#FF3A74B5", ["cs"] = "#FF7A3FB5",
        ["mp3"] = "#FFFA2D48", ["wav"] = "#FFFA2D48", ["flac"] = "#FFFA2D48", ["mp4"] = "#FF5856D6", ["mov"] = "#FF5856D6", ["mkv"] = "#FF5856D6",
        ["exe"] = "#FF48484A", ["msi"] = "#FF48484A", ["iso"] = "#FF48484A",
    };

    /// <summary>Weiße Dokumentseite mit Eselsohr, App-Symbol in der Mitte und Dateityp unten.</summary>
    public static BitmapSource Document(string extension, ImageSource? appIcon)
    {
        var ext = extension.TrimStart('.').ToLowerInvariant();
        return Render(dc =>
        {
            double w = Px * 0.62, h = Px * 0.80, x = (Px - w) / 2, y = Px * 0.08, fold = w * 0.26;
            var page = new StreamGeometry();
            using (var ctx = page.Open())
            {
                ctx.BeginFigure(new Point(x + 6, y), true, true);
                ctx.LineTo(new Point(x + w - fold, y), true, false);
                ctx.LineTo(new Point(x + w, y + fold), true, false);
                ctx.LineTo(new Point(x + w, y + h - 6), true, false);
                ctx.QuadraticBezierTo(new Point(x + w, y + h), new Point(x + w - 6, y + h), true, false);
                ctx.LineTo(new Point(x + 6, y + h), true, false);
                ctx.QuadraticBezierTo(new Point(x, y + h), new Point(x, y + h - 6), true, false);
                ctx.LineTo(new Point(x, y + 6), true, false);
                ctx.QuadraticBezierTo(new Point(x, y), new Point(x + 6, y), true, false);
            }
            page.Freeze();
            dc.DrawGeometry(V(C("#FFFFFFFF"), C("#FFF1F2F5")), new Pen(B(Color.FromArgb(0x30, 0, 0, 0)), 1.2), page);
            var ear = new StreamGeometry();
            using (var ctx = ear.Open())
            {
                ctx.BeginFigure(new Point(x + w - fold, y), true, true);
                ctx.LineTo(new Point(x + w - fold, y + fold - 6), true, false);
                ctx.QuadraticBezierTo(new Point(x + w - fold, y + fold), new Point(x + w - fold + 6, y + fold), true, false);
                ctx.LineTo(new Point(x + w, y + fold), true, false);
            }
            ear.Freeze();
            dc.DrawGeometry(V(C("#FFE6E8EE"), C("#FFD3D6DE")), new Pen(B(Color.FromArgb(0x30, 0, 0, 0)), 1.2), ear);

            if (appIcon is not null)
            {
                double s = w * 0.56;
                dc.DrawImage(appIcon, new Rect(x + (w - s) / 2, y + h * 0.30, s, s));
            }
            if (ext.Length > 0)
            {
                var color = DocColors.TryGetValue(ext, out var hex) ? C(hex) : C("#FF8E8E93");
                var text = Text(ext.ToUpperInvariant().Length > 5 ? ext[..5].ToUpperInvariant() : ext.ToUpperInvariant(), 30, B(Colors.White), FontWeights.Bold);
                double bw = Math.Max(text.Width + 22, w * 0.42), bh = 38;
                var badge = new Rect(x + (w - bw) / 2, y + h - bh - 14, bw, bh);
                dc.DrawRoundedRectangle(B(color), null, badge, 9, 9);
                dc.DrawText(text, new Point(badge.X + (bw - text.Width) / 2, badge.Y + (bh - text.Height) / 2));
            }
        });
    }

    /// <summary>Fotos werden wie auf dem Mac als Vorschau mit weißem Rand gezeigt.</summary>
    public static BitmapSource Photo(BitmapSource thumb) => Render(dc =>
    {
        double ratio = (double)thumb.PixelWidth / Math.Max(1, thumb.PixelHeight);
        double maxS = Px * 0.84;
        double w = ratio >= 1 ? maxS : maxS * ratio, h = ratio >= 1 ? maxS / ratio : maxS;
        var outer = new Rect((Px - w) / 2, (Px - h) / 2, w, h);
        dc.DrawRoundedRectangle(B(Colors.White), new Pen(B(Color.FromArgb(0x26, 0, 0, 0)), 1), outer, 4, 4);
        var inner = outer;
        inner.Inflate(-6, -6);
        dc.DrawImage(thumb, inner);
    });

    // ---------------- Papierkorb ----------------

    public static BitmapSource Trash(bool full) => Render(dc =>
    {
        // Wie der Papierkorb von macOS: hoher, leicht konischer Eimer aus hellem Milchglas
        // mit senkrechten Schlitzen und einem dünnen Rand oben.
        double w = Px * 0.56, h = Px * 0.72, x = (Px - w) / 2, y = Px * 0.17, inset = w * 0.08, r = w * 0.09;
        var body = new StreamGeometry();
        using (var ctx = body.Open())
        {
            ctx.BeginFigure(new Point(x, y), true, true);
            ctx.LineTo(new Point(x + w, y), true, false);
            ctx.LineTo(new Point(x + w - inset, y + h - r), true, false);
            ctx.QuadraticBezierTo(new Point(x + w - inset - r * 0.1, y + h), new Point(x + w - inset - r, y + h), true, false);
            ctx.LineTo(new Point(x + inset + r, y + h), true, false);
            ctx.QuadraticBezierTo(new Point(x + inset + r * 0.1, y + h), new Point(x + inset, y + h - r), true, false);
        }
        body.Freeze();

        if (full)
        {
            var paper = V(C("#FFFFFFFF"), C("#FFE4E6EA"));
            var edge = new Pen(B(Color.FromArgb(0x38, 0, 0, 0)), 1.4);
            dc.DrawEllipse(paper, edge, new Point(x + w * 0.30, y + 2), w * 0.20, w * 0.15);
            dc.DrawEllipse(paper, edge, new Point(x + w * 0.62, y - 4), w * 0.22, w * 0.17);
            dc.DrawEllipse(paper, edge, new Point(x + w * 0.80, y + 6), w * 0.15, w * 0.12);
        }

        var glass = new LinearGradientBrush(new GradientStopCollection
        {
            new(Color.FromArgb(0xF2, 0xF7, 0xF8, 0xFA), 0), new(Color.FromArgb(0xE6, 0xE3, 0xE6, 0xEB), 0.55), new(Color.FromArgb(0xE6, 0xC6, 0xCB, 0xD3), 1),
        }, new Point(0, 0), new Point(0, 1));
        glass.Freeze();
        dc.DrawGeometry(glass, new Pen(B(Color.FromArgb(0x4D, 0x5A, 0x60, 0x6B)), 1.4), body);

        // Seitliches Licht wie bei Glas
        dc.PushClip(body);
        var shine = new LinearGradientBrush(new GradientStopCollection
        {
            new(Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 0), new(Color.FromArgb(0x70, 0xFF, 0xFF, 0xFF), 0.18), new(Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 0.4),
            new(Color.FromArgb(0x00, 0, 0, 0), 0.75), new(Color.FromArgb(0x1A, 0, 0, 0), 1),
        }, new Point(0, 0.5), new Point(1, 0.5));
        shine.Freeze();
        dc.DrawRectangle(shine, null, new Rect(x, y, w, h));
        dc.Pop();

        // Senkrechte Schlitze, die nach unten schmaler zusammenlaufen
        var slot = new Pen(B(Color.FromArgb(0x42, 0x4A, 0x52, 0x60)), w * 0.045) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        var light = new Pen(B(Color.FromArgb(0x8C, 0xFF, 0xFF, 0xFF)), w * 0.018) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        for (int i = 1; i <= 5; i++)
        {
            double t = i / 6.0;
            double topX = x + w * 0.05 + (w * 0.9) * t, botX = x + inset + w * 0.05 + (w - 2 * inset - w * 0.1) * t;
            dc.DrawLine(slot, new Point(topX, y + h * 0.14), new Point(botX, y + h * 0.88));
            dc.DrawLine(light, new Point(topX + w * 0.03, y + h * 0.15), new Point(botX + w * 0.028, y + h * 0.87));
        }

        // Rand oben
        var rim = new Rect(x - w * 0.035, y - w * 0.035, w * 1.07, w * 0.1);
        dc.DrawRoundedRectangle(V(C("#FFFFFFFF"), C("#FFCBD0D8")), new Pen(B(Color.FromArgb(0x55, 0x4A, 0x52, 0x60)), 1.2), rim, rim.Height / 2, rim.Height / 2);
    });

    // ---------------- Hilfen ----------------

    /// <summary>Volle, eckige Kachel ohne Transparenz in den Ecken (typisch für Store-Apps).</summary>
    public static bool IsSquareTile(BitmapSource src)
    {
        var bmp = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
        int w = bmp.PixelWidth, h = bmp.PixelHeight, stride = w * 4;
        if (w < 8 || h < 8) return false;
        var px = new byte[stride * h];
        bmp.CopyPixels(px, stride, 0);
        int m = Math.Max(1, w / 32);
        return new[] { (m, m), (w - 1 - m, m), (m, h - 1 - m), (w - 1 - m, h - 1 - m) }.All(p => px[p.Item2 * stride + p.Item1 * 4 + 3] > 200);
    }

    /// <summary>Erkennt den dünnen weißen Rahmen, den Windows um Programme ohne großes Symbol zeichnet.</summary>
    public static bool HasThinFrame(BitmapSource src)
    {
        var bmp = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
        int w = bmp.PixelWidth, h = bmp.PixelHeight, stride = w * 4;
        var px = new byte[stride * h];
        bmp.CopyPixels(px, stride, 0);
        int Opaque(int y) { int n = 0; for (int x = 0; x < w; x++) if (px[y * stride + x * 4 + 3] > 96) n++; return n; }
        for (int y = 0; y < h / 3; y++)
        {
            int count = Opaque(y);
            if (count == 0) continue;
            return count > w * 0.45 && y + 4 < h && Opaque(y + 4) < w * 0.12;
        }
        return false;
    }

    /// <summary>Manche Programme liefern nur ein kleines Symbol mitten auf großer leerer Fläche –
    /// dann wird auf den sichtbaren Inhalt zugeschnitten (wirkt im Dock sonst winzig).</summary>
    private static BitmapSource TrimTransparent(BitmapSource src)
    {
        var bmp = src.Format == PixelFormats.Pbgra32 || src.Format == PixelFormats.Bgra32 ? src : new FormatConvertedBitmap(src, PixelFormats.Pbgra32, null, 0);
        int w = bmp.PixelWidth, h = bmp.PixelHeight, stride = w * 4;
        var px = new byte[stride * h];
        bmp.CopyPixels(px, stride, 0);
        int minX = w, minY = h, maxX = -1, maxY = -1;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                if (px[y * stride + x * 4 + 3] > 72)
                {
                    if (x < minX) minX = x; if (x > maxX) maxX = x;
                    if (y < minY) minY = y; if (y > maxY) maxY = y;
                }
        if (maxX < 0) return src;
        int cw = maxX - minX + 1, ch = maxY - minY + 1;
        if (Math.Max(cw, ch) >= w - 1) return src;
        int side = Math.Max(cw, ch);
        int cx = Math.Clamp(minX - (side - cw) / 2, 0, Math.Max(0, w - side));
        int cy = Math.Clamp(minY - (side - ch) / 2, 0, Math.Max(0, h - side));
        var crop = new CroppedBitmap(bmp, new Int32Rect(cx, cy, Math.Min(side, w - cx), Math.Min(side, h - cy)));
        crop.Freeze();
        return crop;
    }

    private static readonly Typeface Symbols = new(new FontFamily("Segoe Fluent Icons"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface Ui = new(new FontFamily("Segoe UI Variable Display"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

    private static FormattedText Text(string s, double size, Brush brush, FontWeight weight) =>
        new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(Ui.FontFamily, FontStyles.Normal, weight, FontStretches.Normal), size, brush, 1.0);

    private static void DrawGlyph(DrawingContext dc, string glyph, Rect r, double scale, Brush brush, bool shadow)
    {
        var ft = new FormattedText(glyph, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Symbols, r.Width * scale, brush, 1.0);
        var p = new Point(r.X + (r.Width - ft.Width) / 2, r.Y + (r.Height - ft.Height) / 2);
        if (shadow)
        {
            var sh = new FormattedText(glyph, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Symbols, r.Width * scale, B(Color.FromArgb(0x40, 0, 0, 0)), 1.0);
            dc.DrawText(sh, new Point(p.X, p.Y + 3));
        }
        dc.DrawText(ft, p);
    }
}
