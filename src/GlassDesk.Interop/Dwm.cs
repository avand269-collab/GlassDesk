using System.Runtime.InteropServices;

namespace GlassDesk.Interop;

public enum DwmBackdrop { Auto = 0, None = 1, Mica = 2, Acrylic = 3, Tabbed = 4 }

public enum DwmCorner { Default = 0, DoNotRound = 1, Round = 2, RoundSmall = 3 }

public enum AccentState
{
    Disabled = 0,
    Gradient = 1,
    TransparentGradient = 2,
    BlurBehind = 3,
    AcrylicBlurBehind = 4,
    HostBackdrop = 5,
}

/// <summary>Fenster-Effekte über den Desktop Window Manager (Blur, Ecken, Dunkelmodus).</summary>
public static class Dwm
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWA_BORDER_COLOR = 34;
    private const int DWMWA_SYSTEMBACKDROP_TYPE = 38;
    private const int WCA_ACCENT_POLICY = 19;

    public static bool SetDarkMode(nint hwnd, bool dark)
    {
        int v = dark ? 1 : 0;
        return Native.DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref v, sizeof(int)) == 0;
    }

    public static bool SetCornerPreference(nint hwnd, DwmCorner corner)
    {
        int v = (int)corner;
        return Native.DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref v, sizeof(int)) == 0;
    }

    public static bool SetBorderColorNone(nint hwnd)
    {
        int v = unchecked((int)0xFFFFFFFE); // DWMWA_COLOR_NONE
        return Native.DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref v, sizeof(int)) == 0;
    }

    public static bool SetBackdrop(nint hwnd, DwmBackdrop backdrop)
    {
        int v = (int)backdrop;
        return Native.DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref v, sizeof(int)) == 0;
    }

    public static bool ExtendFrameIntoClientArea(nint hwnd)
    {
        var m = new Native.MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
        return Native.DwmExtendFrameIntoClientArea(hwnd, ref m) == 0;
    }

    /// <summary>Unschärfe hinter dem Fenster. gradientAbgr wird nur bei Acryl genutzt (Format AABBGGRR).</summary>
    public static bool SetAccent(nint hwnd, AccentState state, uint gradientAbgr = 0x01000000)
    {
        var policy = new Native.ACCENTPOLICY { AccentState = (int)state, AccentFlags = 0, GradientColor = gradientAbgr };
        int size = Marshal.SizeOf<Native.ACCENTPOLICY>();
        nint ptr = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(policy, ptr, false);
            var data = new Native.WINDOWCOMPOSITIONATTRIBDATA { Attribute = WCA_ACCENT_POLICY, Data = ptr, SizeOfData = size };
            return Native.SetWindowCompositionAttribute(hwnd, ref data) != 0;
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
    }

    /// <summary>Schneidet das Fenster (inklusive Unschärfe) auf ein abgerundetes Rechteck zu. Werte in Gerätepixeln.</summary>
    public static bool SetRoundedRegion(nint hwnd, int widthPx, int heightPx, int radiusPx)
    {
        if (radiusPx <= 0 || widthPx <= 0 || heightPx <= 0)
            return Native.SetWindowRgn(hwnd, 0, true) != 0;

        nint rgn = Native.CreateRoundRectRgn(0, 0, widthPx + 1, heightPx + 1, radiusPx * 2, radiusPx * 2);
        if (rgn == 0) return false;
        if (Native.SetWindowRgn(hwnd, rgn, true) != 0) return true; // Region gehört jetzt dem System
        Native.DeleteObject(rgn);
        return false;
    }
}
