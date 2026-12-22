using System.Runtime.InteropServices;

namespace GlassDesk.Interop;

/// <summary>Windows-Standardfunktionen für Dateien und Fenster.</summary>
public static class ShellNative
{
    /// <summary>Meldet Fehler an das Protokoll der Anwendung.</summary>
    public static Action<string, Exception>? OnError { get; set; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool SHObjectProperties(nint hwnd, uint type, string name, string? page);

    /// <summary>Öffnet den echten Windows-Dialog "Eigenschaften".</summary>
    public static bool ShowProperties(nint owner, string path) => SHObjectProperties(owner, 2 /*SHOP_FILEPATH*/, path, null);

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct PROPERTYKEY { public Guid fmtid; public int pid; }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROPVARIANT { public ushort vt, r1, r2, r3; public nint p, p2; }

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetAt(int index, out PROPERTYKEY key);
        [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
    }

    [DllImport("shell32.dll")] private static extern int SHGetPropertyStoreForWindow(nint hwnd, ref Guid iid, out IPropertyStore store);
    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PROPVARIANT pv);

    /// <summary>App-Kennung eines Fensters (damit "Einstellungen" und Store-Apps richtig zugeordnet werden).</summary>
    public static string? GetAppId(nint hwnd)
    {
        try
        {
            var iid = typeof(IPropertyStore).GUID;
            if (SHGetPropertyStoreForWindow(hwnd, ref iid, out var store) != 0) return null;
            var key = new PROPERTYKEY { fmtid = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), pid = 5 };
            string? text = null;
            if (store.GetValue(ref key, out var pv) == 0)
            {
                if (pv.vt == 31) text = Marshal.PtrToStringUni(pv.p);
                PropVariantClear(ref pv);
            }
            Marshal.ReleaseComObject(store);
            return text;
        }
        catch (Exception) { return null; }
    }

    // ---------- Datenobjekt zum Ziehen, wie es der Explorer anbietet ----------

    [ComImport, Guid("b63ea76d-1f85-456f-a19c-48159efa858b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemArray
    {
        [PreserveSig] int BindToHandler(nint ctx, ref Guid handler, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out System.Runtime.InteropServices.ComTypes.IDataObject result);
    }

    [DllImport("shell32.dll")] private static extern int SHCreateShellItemArrayFromIDLists(uint count, [MarshalAs(UnmanagedType.LPArray)] nint[] pidls, out IShellItemArray items);

    public static System.Runtime.InteropServices.ComTypes.IDataObject? CreateDataObject(IReadOnlyList<string> paths)
    {
        var pidls = new List<nint>();
        try
        {
            foreach (var p in paths)
            {
                if (SHParseDisplayName(p, 0, out var pidl, 0, out _) != 0) return null;
                pidls.Add(pidl);
            }
            if (pidls.Count == 0 || SHCreateShellItemArrayFromIDLists((uint)pidls.Count, pidls.ToArray(), out var items) != 0) return null;
            var handler = new Guid("b8c0bd9f-ed24-455c-83e6-d5390c4fe8c4"); // BHID_DataObject
            var iid = typeof(System.Runtime.InteropServices.ComTypes.IDataObject).GUID;
            int hr = items.BindToHandler(0, ref handler, ref iid, out var data);
            Marshal.ReleaseComObject(items);
            return hr == 0 ? data : null;
        }
        finally { foreach (var p in pidls) CoTaskMemFree(p); }
    }

    // ---------- Das echte Windows-Kontextmenü ----------

    [ComImport, Guid("000214E6-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellFolder
    {
        void ParseDisplayName(); void EnumObjects(); void BindToObject(); void BindToStorage();
        void CompareIDs(); void CreateViewObject(); void GetAttributesOf();
        [PreserveSig] int GetUIObjectOf(nint owner, uint count, [MarshalAs(UnmanagedType.LPArray)] nint[] pidls, ref Guid iid, nint reserved, [MarshalAs(UnmanagedType.IUnknown)] out object result);
    }

    [ComImport, Guid("000214E4-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IContextMenu
    {
        [PreserveSig] int QueryContextMenu(nint menu, uint index, uint first, uint last, uint flags);
        [PreserveSig] int InvokeCommand(ref CMINVOKECOMMANDINFO info);
        [PreserveSig] int GetCommandString(nuint cmd, uint type, nint reserved, nint name, uint max);
    }

    [ComImport, Guid("000214F4-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IContextMenu2
    {
        [PreserveSig] int QueryContextMenu(nint menu, uint index, uint first, uint last, uint flags);
        [PreserveSig] int InvokeCommand(ref CMINVOKECOMMANDINFO info);
        [PreserveSig] int GetCommandString(nuint cmd, uint type, nint reserved, nint name, uint max);
        [PreserveSig] int HandleMenuMsg(uint msg, nint w, nint l);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CMINVOKECOMMANDINFO
    {
        public int cbSize; public uint fMask; public nint hwnd; public nint lpVerb;
        public nint lpParameters, lpDirectory; public int nShow; public uint dwHotKey; public nint hIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHParseDisplayName(string name, nint ctx, out nint pidl, uint inFlags, out uint outFlags);
    [DllImport("shell32.dll")] private static extern int SHBindToParent(nint pidl, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IShellFolder folder, out nint child);
    [DllImport("ole32.dll")] private static extern void CoTaskMemFree(nint p);
    [DllImport("user32.dll")] private static extern nint CreatePopupMenu();
    [DllImport("user32.dll")] private static extern bool DestroyMenu(nint menu);
    [DllImport("user32.dll")] private static extern int TrackPopupMenuEx(nint menu, uint flags, int x, int y, nint hwnd, nint p);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint hwnd);

    /// <summary>Zeigt das vollständige Windows-Rechtsklickmenü (auch 7-Zip, Teilen, "Öffnen mit" …).</summary>
    public static void ShowContextMenu(nint hwnd, IReadOnlyList<string> paths, int x, int y)
    {
        var pidls = new List<nint>();
        nint menu = 0;
        var source = System.Windows.Interop.HwndSource.FromHwnd(hwnd);
        System.Windows.Interop.HwndSourceHook? hook = null;
        try
        {
            IShellFolder? parent = null;
            var children = new List<nint>();
            var iidFolder = typeof(IShellFolder).GUID;
            foreach (var p in paths)
            {
                if (SHParseDisplayName(p, 0, out var pidl, 0, out _) != 0) continue;
                pidls.Add(pidl);
                if (SHBindToParent(pidl, ref iidFolder, out var folder, out var child) != 0) continue;
                parent ??= folder;
                children.Add(child);
            }
            if (parent is null || children.Count == 0) return;
            var iidMenu = typeof(IContextMenu).GUID;
            if (parent.GetUIObjectOf(hwnd, (uint)children.Count, children.ToArray(), ref iidMenu, 0, out var obj) != 0) return;
            var cm = (IContextMenu)obj;
            var cm2 = obj as IContextMenu2;
            menu = CreatePopupMenu();
            cm.QueryContextMenu(menu, 0, 1, 0x7FFF, 0x4 /*CMF_EXPLORE*/);
            if (cm2 is not null && source is not null)
            {
                // Untermenüs ("Öffnen mit", "Senden an") brauchen diese Nachrichten
                hook = (nint h, int msg, nint w, nint l, ref bool handled) =>
                {
                    if (msg is 0x0117 or 0x002B or 0x002C) { cm2.HandleMenuMsg((uint)msg, w, l); handled = true; }
                    return 0;
                };
                source.AddHook(hook);
            }
            SetForegroundWindow(hwnd);
            int cmd = TrackPopupMenuEx(menu, 0x0100 /*TPM_RETURNCMD*/, x, y, hwnd, 0);
            if (cmd > 0)
            {
                var info = new CMINVOKECOMMANDINFO { cbSize = Marshal.SizeOf<CMINVOKECOMMANDINFO>(), hwnd = hwnd, lpVerb = cmd - 1, nShow = 1 };
                cm.InvokeCommand(ref info);
            }
        }
        catch (Exception ex) { OnError?.Invoke("Befehl aus dem Windows-Menü fehlgeschlagen", ex); }
        finally
        {
            if (hook is not null) source?.RemoveHook(hook);
            if (menu != 0) DestroyMenu(menu);
            foreach (var p in pidls) CoTaskMemFree(p);
        }
    }

    // ---------- Fenster-Vorschau (wie die Windows-Taskleiste) ----------

    [StructLayout(LayoutKind.Sequential)]
    private struct DWM_THUMBNAIL_PROPERTIES
    {
        public uint dwFlags; public Native.RECT rcDestination, rcSource; public byte opacity;
        [MarshalAs(UnmanagedType.Bool)] public bool fVisible, fSourceClientAreaOnly;
    }

    [DllImport("dwmapi.dll")] private static extern int DwmRegisterThumbnail(nint dest, nint src, out nint thumb);
    [DllImport("dwmapi.dll")] private static extern int DwmUnregisterThumbnail(nint thumb);
    [DllImport("dwmapi.dll")] private static extern int DwmUpdateThumbnailProperties(nint thumb, ref DWM_THUMBNAIL_PROPERTIES p);
    [DllImport("dwmapi.dll")] private static extern int DwmQueryThumbnailSourceSize(nint thumb, out Win.POINT size);

    public static nint RegisterThumbnail(nint dest, nint src) => DwmRegisterThumbnail(dest, src, out var t) == 0 ? t : 0;
    public static void UnregisterThumbnail(nint t) { if (t != 0) DwmUnregisterThumbnail(t); }
    public static (int w, int h) ThumbnailSize(nint t) => DwmQueryThumbnailSourceSize(t, out var s) == 0 ? (s.X, s.Y) : (0, 0);

    public static void PlaceThumbnail(nint t, Native.RECT dest)
    {
        var p = new DWM_THUMBNAIL_PROPERTIES { dwFlags = 0x1 | 0x4 | 0x8, rcDestination = dest, opacity = 255, fVisible = true };
        DwmUpdateThumbnailProperties(t, ref p);
    }

    // ---------- Mauszeiger kurz vergrößern ----------

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint LoadImage(nint inst, string name, uint type, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern bool SetSystemCursor(nint cursor, uint id);
    [DllImport("user32.dll")] private static extern bool SystemParametersInfo(uint action, uint param, nint pv, uint ini);

    public static bool SetArrowCursor(string file, int size)
    {
        nint h = LoadImage(0, file, 2 /*IMAGE_CURSOR*/, size, size, 0x10 /*LR_LOADFROMFILE*/);
        return h != 0 && SetSystemCursor(h, 32512 /*OCR_NORMAL*/);
    }

    public static void ReloadCursors() => SystemParametersInfo(0x57, 0, 0, 0);

    [DllImport("psapi.dll")] private static extern bool EmptyWorkingSet(nint process);
    [DllImport("kernel32.dll")] private static extern nint GetCurrentProcess();

    /// <summary>Gibt nicht benötigten Arbeitsspeicher an Windows zurück.</summary>
    public static void TrimMemory() => EmptyWorkingSet(GetCurrentProcess());
}
