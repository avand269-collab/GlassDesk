using System.Runtime.InteropServices;

namespace GlassDesk.Interop;

/// <summary>
/// Ton teilen: Was auf dem Standard-Ausgabegerät läuft (z. B. AirPods), wird zusätzlich auf einem zweiten Gerät
/// (z. B. Headset eines Gastes) abgespielt. Nutzt nur die normale Windows-Audioschnittstelle (WASAPI-Loopback):
/// kein Treiber, kein virtuelles Gerät, nichts wird in andere Programme geladen. Stop() beendet alles sofort.
/// </summary>
public static class AudioShare
{
    public sealed record Device(string Id, string Name, bool IsDefault);

    private static Thread? _thread;
    private static volatile bool _run;
    private static volatile int _delayMs;

    public static bool IsRunning => _thread is { IsAlive: true };
    public static string? TargetId { get; private set; }
    /// <summary>Letzter Fehler (für die Anzeige), sonst null.</summary>
    public static string? LastError { get; private set; }

    /// <summary>Verzögerung für das zweite Gerät in Millisekunden (gleicht Bluetooth-Verzögerung aus).</summary>
    public static int DelayMs { get => _delayMs; set => _delayMs = Math.Clamp(value, 0, 600); }

    /// <summary>Alle aktiven Ausgabegeräte.</summary>
    /// <summary>Fehler beim letzten Auflisten der Geräte (null = alles gut).</summary>
    public static string? ListError { get; private set; }

    public static List<Device> Outputs()
    {
        // Die selbst deklarierten COM-Schnittstellen funktionieren nur im MTA – das Einstellungsfenster läuft im STA
        if (Thread.CurrentThread.GetApartmentState() != ApartmentState.MTA)
        {
            List<Device> result = new();
            var t = new Thread(() => result = ReadOutputs()) { IsBackground = true };
            t.SetApartmentState(ApartmentState.MTA);
            t.Start();
            t.Join(5000);
            return result;
        }
        return ReadOutputs();
    }

    private static List<Device> ReadOutputs()
    {
        var list = new List<Device>();
        try
        {
            var en = CreateEnumerator();
            string? defaultId = null;
            if (en.GetDefaultAudioEndpoint(0, 1, out var def) == 0 && def is not null) { def.GetId(out defaultId); Marshal.ReleaseComObject(def); }
            if (en.EnumAudioEndpoints(0 /*eRender*/, 1 /*ACTIVE*/, out var col) != 0) return list;
            col.GetCount(out uint n);
            for (uint i = 0; i < n; i++)
            {
                if (col.Item(i, out var dev) != 0) continue;
                dev.GetId(out var id);
                list.Add(new Device(id, FriendlyName(dev) ?? id, id == defaultId));
                Marshal.ReleaseComObject(dev);
            }
            Marshal.ReleaseComObject(col);
            ListError = null;
        }
        catch (Exception ex) { ListError = ex.GetType().Name + ": " + ex.Message; }
        return list;
    }

    public static void Start(string targetId, int delayMs)
    {
        Stop();
        TargetId = targetId;
        DelayMs = delayMs;
        LastError = null;
        _run = true;
        _thread = new Thread(() => Pump(targetId)) { IsBackground = true, Name = "GlassDesk Ton teilen", Priority = ThreadPriority.AboveNormal };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    public static void Stop()
    {
        _run = false;
        _thread?.Join(1500);
        _thread = null;
        TargetId = null;
    }

    private static void Pump(string targetId)
    {
        IAudioClient? capture = null, render = null;
        nint format = 0;
        try
        {
            var en = CreateEnumerator();
            Check(en.GetDefaultAudioEndpoint(0, 1, out var source), "Kein Standard-Ausgabegerät");
            source.GetId(out var sourceId);
            if (sourceId == targetId) throw new InvalidOperationException("Das zweite Gerät ist schon das Standardgerät.");
            Check(en.GetDevice(targetId, out var target), "Zweites Gerät nicht gefunden");

            capture = Activate(source);
            render = Activate(target);
            Check(capture.GetMixFormat(out format), "Format");
            int blockAlign = Marshal.ReadInt16(format, 12);
            int rate = Marshal.ReadInt32(format, 4);
            const long buffer = 2_000_000; // 200 ms in 100-ns-Schritten
            Check(capture.Initialize(0 /*SHARED*/, 0x00020000 /*LOOPBACK*/, buffer, 0, format, 0), "Aufnahme starten");
            // Windows wandelt das Format selbst um, falls das zweite Gerät anders arbeitet
            Check(render.Initialize(0, unchecked((int)0x80000000 | 0x08000000) /*AUTOCONVERTPCM | SRC_DEFAULT_QUALITY*/, buffer, 0, format, 0), "Wiedergabe starten");
            render.GetBufferSize(out uint renderFrames);

            var iidCap = typeof(IAudioCaptureClient).GUID;
            var iidRen = typeof(IAudioRenderClient).GUID;
            Check(capture.GetService(ref iidCap, out var capObj), "Aufnahme");
            Check(render.GetService(ref iidRen, out var renObj), "Wiedergabe");
            var cap = (IAudioCaptureClient)capObj;
            var ren = (IAudioRenderClient)renObj;

            var queue = new Queue<byte[]>();
            long queued = 0;
            int bytesPerMs = Math.Max(1, rate * blockAlign / 1000);
            // Vorlauf aus Stille = Verzögerung für das zweite Gerät
            void PadSilence(long bytes) { if (bytes <= 0) return; bytes -= bytes % blockAlign; queue.Enqueue(new byte[bytes]); queued += bytes; }
            PadSilence((long)DelayMs * bytesPerMs);
            int appliedDelay = DelayMs;

            Check(capture.Start(), "Aufnahme");
            Check(render.Start(), "Wiedergabe");
            while (_run)
            {
                Thread.Sleep(8);
                if (DelayMs != appliedDelay)
                {
                    // Regler bewegt: Puffer passend auffüllen oder kürzen
                    long diff = (long)(DelayMs - appliedDelay) * bytesPerMs;
                    if (diff > 0) PadSilence(diff); else Drop(queue, ref queued, -diff, blockAlign);
                    appliedDelay = DelayMs;
                }

                while (cap.GetNextPacketSize(out uint packet) == 0 && packet > 0)
                {
                    if (cap.GetBuffer(out nint data, out uint frames, out uint flags, out _, out _) != 0) break;
                    var chunk = new byte[frames * blockAlign];
                    if ((flags & 0x2 /*SILENT*/) == 0 && data != 0) Marshal.Copy(data, chunk, 0, chunk.Length);
                    cap.ReleaseBuffer(frames);
                    queue.Enqueue(chunk);
                    queued += chunk.Length;
                }

                // Uhren beider Geräte laufen nie exakt gleich: zu viel Vorrat abbauen, damit die Verzögerung nicht wächst
                long limit = (long)(appliedDelay + 120) * bytesPerMs;
                if (queued > limit) Drop(queue, ref queued, queued - (long)appliedDelay * bytesPerMs, blockAlign);

                render.GetCurrentPadding(out uint padding);
                uint free = renderFrames - padding;
                uint want = (uint)Math.Min(free, queued / blockAlign);
                if (want == 0) continue;
                if (ren.GetBuffer(want, out nint dst) != 0) continue;
                int offset = 0, total = (int)(want * blockAlign);
                while (offset < total && queue.Count > 0)
                {
                    var head = queue.Peek();
                    int n = Math.Min(head.Length, total - offset);
                    Marshal.Copy(head, 0, dst + offset, n);
                    offset += n;
                    queued -= n;
                    if (n == head.Length) queue.Dequeue();
                    else { queue.Dequeue(); var rest = new byte[head.Length - n]; Array.Copy(head, n, rest, 0, rest.Length); Requeue(queue, rest); }
                }
                ren.ReleaseBuffer(want, 0);
            }
        }
        catch (Exception ex) { LastError = ex.Message; }
        finally
        {
            try { capture?.Stop(); } catch (Exception) { }
            try { render?.Stop(); } catch (Exception) { }
            if (format != 0) Marshal.FreeCoTaskMem(format);
        }
    }

    private static void Requeue(Queue<byte[]> queue, byte[] first)
    {
        var rest = queue.ToArray();
        queue.Clear();
        queue.Enqueue(first);
        foreach (var r in rest) queue.Enqueue(r);
    }

    private static void Drop(Queue<byte[]> queue, ref long queued, long bytes, int align)
    {
        bytes -= bytes % align;
        while (bytes > 0 && queue.Count > 0)
        {
            var head = queue.Dequeue();
            if (head.Length <= bytes) { bytes -= head.Length; queued -= head.Length; continue; }
            var rest = new byte[head.Length - bytes];
            Array.Copy(head, bytes, rest, 0, rest.Length);
            queued -= bytes;
            Requeue(queue, rest);
            bytes = 0;
        }
    }

    private static IAudioClient Activate(IMMDevice device)
    {
        var iid = typeof(IAudioClient).GUID;
        Check(device.Activate(ref iid, 0x17, 0, out var o), "Gerät öffnen");
        return (IAudioClient)o;
    }

    private static void Check(int hr, string what) { if (hr != 0) throw new InvalidOperationException($"{what} (0x{hr:X8})"); }

    private static string? FriendlyName(IMMDevice dev)
    {
        if (dev.OpenPropertyStore(0, out var store) != 0) return null;
        var key = new PROPERTYKEY { fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), pid = 14 };
        if (store.GetValue(ref key, out var pv) != 0) return null;
        string? name = pv.vt == 31 ? Marshal.PtrToStringUni(pv.p) : null;
        PropVariantClear(ref pv);
        return name;
    }

    // ------------------------------------------------------------ Windows Core Audio (mmdeviceapi.h, audioclient.h)

    // Ohne eigene ComImport-Klasse: die Lautstärke-Steuerung nutzt dieselbe CLSID, zwei solche Klassen vertragen sich nicht
    private static readonly Guid EnumeratorClsid = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static IMMDeviceEnumerator CreateEnumerator() =>
        (IMMDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(EnumeratorClsid, throwOnError: true)!)!;

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int Item(uint index, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, nint activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
        [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore store);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out int state);
    }

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetAt(int index, out PROPERTYKEY key);
        [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
    }

    [StructLayout(LayoutKind.Sequential)] private struct PROPERTYKEY { public Guid fmtid; public int pid; }
    [StructLayout(LayoutKind.Sequential)] private struct PROPVARIANT { public ushort vt; public ushort r1, r2, r3; public nint p; public nint p2; }
    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PROPVARIANT pv);

    [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        [PreserveSig] int Initialize(int shareMode, int streamFlags, long bufferDuration, long periodicity, nint format, nint sessionGuid);
        [PreserveSig] int GetBufferSize(out uint frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out uint padding);
        [PreserveSig] int IsFormatSupported(int shareMode, nint format, out nint closest);
        [PreserveSig] int GetMixFormat(out nint format);
        [PreserveSig] int GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(nint handle);
        [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out nint data, out uint frames, out uint flags, out ulong devicePosition, out ulong qpcPosition);
        [PreserveSig] int ReleaseBuffer(uint frames);
        [PreserveSig] int GetNextPacketSize(out uint frames);
    }

    [ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioRenderClient
    {
        [PreserveSig] int GetBuffer(uint frames, out nint data);
        [PreserveSig] int ReleaseBuffer(uint frames, uint flags);
    }
}
