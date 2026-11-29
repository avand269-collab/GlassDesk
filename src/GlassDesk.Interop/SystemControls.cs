using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace GlassDesk.Interop;

// =====================================================================
//  Lautstärke (Windows Core Audio)
// =====================================================================

/// <summary>Lautstärke und Stummschaltung des Standard-Ausgabegeräts.</summary>
public static class Audio
{
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumeratorCom { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out nint devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, nint activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
        [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore store);
    }

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetAt(int index, out PROPERTYKEY key);
        [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROPERTYKEY { public Guid fmtid; public int pid; }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROPVARIANT { public ushort vt; public ushort r1, r2, r3; public nint p; public nint p2; }

    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PROPVARIANT pv);

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(nint notify);
        [PreserveSig] int UnregisterControlChangeNotify(nint notify);
        [PreserveSig] int GetChannelCount(out uint count);
        [PreserveSig] int SetMasterVolumeLevel(float level, ref Guid ctx);
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid ctx);
        [PreserveSig] int GetMasterVolumeLevel(out float level);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        [PreserveSig] int SetChannelVolumeLevel(uint ch, float level, ref Guid ctx);
        [PreserveSig] int SetChannelVolumeLevelScalar(uint ch, float level, ref Guid ctx);
        [PreserveSig] int GetChannelVolumeLevel(uint ch, out float level);
        [PreserveSig] int GetChannelVolumeLevelScalar(uint ch, out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid ctx);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }

    private static (IAudioEndpointVolume vol, IMMDevice dev)? Open()
    {
        try
        {
            var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
            if (en.GetDefaultAudioEndpoint(0 /*eRender*/, 1 /*eMultimedia*/, out var dev) != 0 || dev is null) return null;
            var iid = typeof(IAudioEndpointVolume).GUID;
            if (dev.Activate(ref iid, 0x17 /*CLSCTX_ALL*/, 0, out var o) != 0) return null;
            return ((IAudioEndpointVolume)o, dev);
        }
        catch (Exception) { return null; }
    }

    /// <summary>Lautstärke 0..1, Stumm, Gerätename – oder null, wenn kein Ausgabegerät existiert.</summary>
    public static (float level, bool muted, string device)? Get()
    {
        var o = Open();
        if (o is null) return null;
        var (vol, dev) = o.Value;
        vol.GetMasterVolumeLevelScalar(out float level);
        vol.GetMute(out bool muted);
        string name = "Lautsprecher";
        try
        {
            if (dev.OpenPropertyStore(0, out var store) == 0)
            {
                var key = new PROPERTYKEY { fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), pid = 14 };
                if (store.GetValue(ref key, out var pv) == 0)
                {
                    if (pv.vt == 31) name = Marshal.PtrToStringUni(pv.p) ?? name;
                    PropVariantClear(ref pv);
                }
            }
        }
        catch (Exception) { }
        return (level, muted, name);
    }

    [ComVisible(true), Guid("657804FA-D6AD-4496-8A60-352752AF4F89"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IVolumeCallback { [PreserveSig] int OnNotify(nint data); }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    private sealed class VolumeCallback(Action<float, bool> changed) : IVolumeCallback
    {
        public int OnNotify(nint data)
        {
            // AUDIO_VOLUME_NOTIFICATION_DATA: Guid (16 Byte), BOOL stumm, float Lautstärke
            try { changed(Marshal.PtrToStructure<float>(data + 20), Marshal.ReadInt32(data + 16) != 0); }
            catch (Exception) { }
            return 0;
        }
    }

    private sealed class VolumeWatch(IAudioEndpointVolume volume, nint callback) : IDisposable
    {
        private nint _callback = callback;
        public void Dispose()
        {
            if (_callback == 0) return;
            volume.UnregisterControlChangeNotify(_callback);
            Marshal.Release(_callback);
            _callback = 0;
        }
    }

    /// <summary>Meldet Lautstärke-Änderungen, ohne ständig nachzufragen.</summary>
    public static IDisposable? Watch(Action<float, bool> changed)
    {
        try
        {
            if (Open() is not { } o) return null;
            var callback = Marshal.GetComInterfaceForObject(new VolumeCallback(changed), typeof(IVolumeCallback));
            if (o.vol.RegisterControlChangeNotify(callback) == 0) return new VolumeWatch(o.vol, callback);
            Marshal.Release(callback);
        }
        catch (Exception) { }
        return null;
    }

    public static bool SetLevel(float level)
    {
        var o = Open();
        if (o is null) return false;
        var ctx = Guid.Empty;
        return o.Value.vol.SetMasterVolumeLevelScalar(Math.Clamp(level, 0f, 1f), ref ctx) == 0;
    }

    public static bool SetMute(bool mute)
    {
        var o = Open();
        if (o is null) return false;
        var ctx = Guid.Empty;
        return o.Value.vol.SetMute(mute, ref ctx) == 0;
    }
}

// =====================================================================
//  Helligkeit externer Monitore (DDC/CI)
// =====================================================================

/// <summary>Helligkeit über DDC/CI – funktioniert bei vielen externen Monitoren,
/// wenn DDC/CI im Monitormenü aktiv ist. Langsam (~50 ms pro Aufruf): nicht im UI-Thread nutzen.</summary>
public static class Brightness
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PHYSICAL_MONITOR { public nint hPhysicalMonitor; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string description; }

    [DllImport("dxva2.dll")] private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(nint hMonitor, out uint count);
    [DllImport("dxva2.dll")] private static extern bool GetPhysicalMonitorsFromHMONITOR(nint hMonitor, uint count, [Out] PHYSICAL_MONITOR[] monitors);
    [DllImport("dxva2.dll")] private static extern bool GetMonitorBrightness(nint h, out uint min, out uint cur, out uint max);
    [DllImport("dxva2.dll")] private static extern bool SetMonitorBrightness(nint h, uint value);
    [DllImport("dxva2.dll")] private static extern bool DestroyPhysicalMonitors(uint count, PHYSICAL_MONITOR[] monitors);

    private static T? With<T>(nint hMonitor, Func<nint, T?> action)
    {
        if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hMonitor, out uint n) || n == 0) return default;
        var arr = new PHYSICAL_MONITOR[n];
        if (!GetPhysicalMonitorsFromHMONITOR(hMonitor, n, arr)) return default;
        try { return action(arr[0].hPhysicalMonitor); }
        finally { DestroyPhysicalMonitors(n, arr); }
    }

    /// <summary>Helligkeit 0..1 oder null, wenn der Monitor es nicht unterstützt.</summary>
    public static double? Get(nint hMonitor) => With<double?>(hMonitor, h =>
        GetMonitorBrightness(h, out uint min, out uint cur, out uint max) && max > min ? (cur - min) / (double)(max - min) : null);

    public static bool Set(nint hMonitor, double value) => With(hMonitor, h =>
    {
        if (!GetMonitorBrightness(h, out uint min, out _, out uint max) || max <= min) return false;
        return SetMonitorBrightness(h, (uint)Math.Round(min + (max - min) * Math.Clamp(value, 0, 1)));
    });
}

// =====================================================================
//  Energieprofile
// =====================================================================

public sealed record PowerPlan(Guid Id, string Name, bool IsActive);

public static class PowerPlans
{
    static PowerPlans() => System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);

    [DllImport("powrprof.dll")] private static extern uint PowerSetActiveScheme(nint root, ref Guid scheme);

    private static readonly Regex Line = new(@"([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})\s+\((.+?)\)\s*(\*)?", RegexOptions.Compiled);

    /// <summary>Liest die Energieprofile über powercfg (sprachunabhängig über die GUIDs).</summary>
    public static List<PowerPlan> List()
    {
        var list = new List<PowerPlan>();
        try
        {
            var psi = new ProcessStartInfo("powercfg.exe", "/list") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true, StandardOutputEncoding = System.Text.Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage) };
            using var p = Process.Start(psi)!;
            var output = p.StandardOutput.ReadToEnd();
            p.WaitForExit(3000);
            foreach (Match m in Line.Matches(output))
                list.Add(new PowerPlan(Guid.Parse(m.Groups[1].Value), m.Groups[2].Value.Trim(), m.Groups[3].Success));
        }
        catch (Exception) { }
        return list;
    }

    public static bool Activate(Guid id) => PowerSetActiveScheme(0, ref id) == 0;
}

// =====================================================================
//  Fensterregionen aus mehreren abgerundeten Rechtecken (Control Center)
// =====================================================================

public static class Regions
{
    [DllImport("gdi32.dll")] private static extern nint CreateRectRgn(int l, int t, int r, int b);
    [DllImport("gdi32.dll")] private static extern int CombineRgn(nint dest, nint a, nint b, int mode);

    [StructLayout(LayoutKind.Sequential)]
    private struct DWM_BLURBEHIND { public uint dwFlags; [MarshalAs(UnmanagedType.Bool)] public bool fEnable; public nint hRgnBlur; [MarshalAs(UnmanagedType.Bool)] public bool fTransitionOnMaximized; }

    [DllImport("dwmapi.dll")] private static extern int DwmEnableBlurBehindWindow(nint hwnd, ref DWM_BLURBEHIND bb);

    private static nint Build(IReadOnlyList<(int x, int y, int w, int h, int r)> rects)
    {
        nint combined = CreateRectRgn(0, 0, 0, 0);
        foreach (var (x, y, w, h, r) in rects)
        {
            nint part = Native.CreateRoundRectRgn(x, y, x + w + 1, y + h + 1, r * 2, r * 2);
            CombineRgn(combined, combined, part, 2 /*RGN_OR*/);
            Native.DeleteObject(part);
        }
        return combined;
    }

    /// <summary>Fenster nur dort sichtbar (und weichgezeichnet), wo die Kacheln liegen.</summary>
    public static bool SetRoundRects(nint hwnd, IEnumerable<(int x, int y, int w, int h, int r)> rects)
    {
        var list = rects.ToList();
        // 1) Unschärfe nur innerhalb der Kacheln (sonst zeichnet Windows sie über das ganze Fenster)
        nint blurRgn = Build(list);
        var bb = new DWM_BLURBEHIND { dwFlags = 0x1 | 0x2 /*ENABLE|BLURREGION*/, fEnable = true, hRgnBlur = blurRgn };
        DwmEnableBlurBehindWindow(hwnd, ref bb);
        Native.DeleteObject(blurRgn);
        // 2) Fensterform (Klicks in den Lücken gehen durch)
        nint shape = Build(list);
        if (Native.SetWindowRgn(hwnd, shape, true) != 0) return true;
        Native.DeleteObject(shape);
        return false;
    }
}
