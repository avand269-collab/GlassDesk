using System.Runtime.InteropServices;

namespace GlassDesk.Interop;

/// <summary>Holt Symbole und Vorschaubilder genau so, wie der Windows-Explorer sie anzeigt.</summary>
public static class ShellImages
{
    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE { public int cx, cy; }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(SIZE size, int flags, out nint phbm);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(string path, nint bindCtx,
        [MarshalAs(UnmanagedType.LPStruct)] Guid riid, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory item);

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAP { public int bmType, bmWidth, bmHeight, bmWidthBytes; public ushort bmPlanes, bmBitsPixel; public nint bmBits; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER { public uint biSize; public int biWidth, biHeight; public ushort biPlanes, biBitCount; public uint biCompression, biSizeImage; public int biXPelsPerMeter, biYPelsPerMeter; public uint biClrUsed, biClrImportant; }

    [StructLayout(LayoutKind.Sequential)]
    private struct DIBSECTION { public BITMAP dsBm; public BITMAPINFOHEADER dsBmih; public uint f0, f1, f2; public nint dshSection; public uint dsOffset; }

    [DllImport("gdi32.dll")]
    private static extern int GetObject(nint h, int size, out DIBSECTION ds);

    private const int SIIGBF_BIGGERSIZEOK = 0x1, SIIGBF_ICONONLY = 0x4, SIIGBF_THUMBNAILONLY = 0x8;

    /// <summary>Liefert BGRA-Pixel (vormultipliziert) oder null. Auf einem STA-Thread aufrufen.</summary>
    public static (int width, int height, byte[] pixels)? Get(string pathOrParsingName, int sizePx, bool iconOnly)
    {
        nint hbm = 0;
        try
        {
            Guid iid = typeof(IShellItemImageFactory).GUID;
            SHCreateItemFromParsingName(pathOrParsingName, 0, iid, out var factory);
            int flags = SIIGBF_BIGGERSIZEOK | (iconOnly ? SIIGBF_ICONONLY : SIIGBF_THUMBNAILONLY);
            int hr = factory.GetImage(new SIZE { cx = sizePx, cy = sizePx }, flags, out hbm);
            Marshal.ReleaseComObject(factory);
            if (hr != 0 || hbm == 0) return null;

            if (GetObject(hbm, Marshal.SizeOf<DIBSECTION>(), out var ds) == 0 || ds.dsBm.bmBits == 0) return null;
            int w = ds.dsBm.bmWidth, h = ds.dsBm.bmHeight, stride = ds.dsBm.bmWidthBytes;
            if (ds.dsBm.bmBitsPixel != 32) return null;
            var raw = new byte[stride * h];
            Marshal.Copy(ds.dsBm.bmBits, raw, 0, raw.Length);

            // Symbole liegen "von unten nach oben" im Speicher, echte Vorschaubilder dagegen
            // von oben nach unten – obwohl Windows bei beiden dieselbe Höhe meldet (per Test geprüft).
            bool bottomUp = iconOnly && ds.dsBmih.biHeight > 0;
            var pixels = new byte[w * 4 * h];
            for (int y = 0; y < h; y++)
            {
                int src = (bottomUp ? h - 1 - y : y) * stride;
                Buffer.BlockCopy(raw, src, pixels, y * w * 4, w * 4);
            }

            // Manche Symbole haben gar keinen Alphakanal – dann wäre alles unsichtbar.
            bool anyAlpha = false;
            for (int i = 3; i < pixels.Length; i += 4) if (pixels[i] != 0) { anyAlpha = true; break; }
            if (!anyAlpha) for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255;

            return (w, h, pixels);
        }
        catch (Exception)
        {
            return null;
        }
        finally
        {
            if (hbm != 0) Native.DeleteObject(hbm);
        }
    }
}
