using System.Numerics;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using GlassDesk.Core;
using GlassDesk.Interop;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;

namespace GlassDesk.App.Shell;

/// <summary>
/// Echte, weich abgerundete Glasflächen über die Windows-Kompositions-API (HostBackdropBrush) –
/// dieselbe Technik, mit der Windows selbst Acryl zeichnet. Ein unsichtbares Fenster ohne eigene
/// Pixel trägt beliebig viele runde Unschärfe-Flächen; überall sonst bleibt es durchsichtig.
/// </summary>
public sealed class CompositionBackdrop : IDisposable
{
    [ComImport, Guid("29E691FA-4567-4DCA-B319-D0F207EB6807"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ICompositorDesktopInterop
    {
        [PreserveSig] int CreateDesktopWindowTarget(nint hwnd, [MarshalAs(UnmanagedType.Bool)] bool isTopmost, out nint target);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DispatcherQueueOptions { public int dwSize; public int threadType; public int apartmentType; }

    [DllImport("CoreMessaging.dll")]
    private static extern int CreateDispatcherQueueController(DispatcherQueueOptions options, out nint controller);

    private static nint _queueController;
    private static Compositor? _compositor;

    private readonly HwndSource _window;
    private readonly DesktopWindowTarget _target;
    private readonly ContainerVisual _root;
    private readonly List<(SpriteVisual Sprite, CompositionRoundedRectangleGeometry Shape)> _shapes = new();
    private nint _owner;
    private System.Windows.Threading.DispatcherTimer? _follow;

    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint hwnd, uint cmd);
    private const uint GW_HWNDNEXT = 2;

    public nint Handle => _window.Handle;

    private static Compositor Shared()
    {
        if (_compositor is not null) return _compositor;
        if (global::Windows.System.DispatcherQueue.GetForCurrentThread() is null)
        {
            var opts = new DispatcherQueueOptions { dwSize = Marshal.SizeOf<DispatcherQueueOptions>(), threadType = 2 /*aktueller Thread*/, apartmentType = 2 /*STA*/ };
            Marshal.ThrowExceptionForHR(CreateDispatcherQueueController(opts, out _queueController));
        }
        _compositor = new Compositor();
        return _compositor;
    }

    /// <param name="screenPx">Fensterrechteck in Bildschirm-Pixeln.</param>
    public CompositionBackdrop(Native.RECT screenPx)
    {
        var comp = Shared();
        const int WS_POPUP = unchecked((int)0x80000000);
        const int WS_EX_NOREDIRECTIONBITMAP = 0x00200000, WS_EX_TOOLWINDOW = 0x80, WS_EX_TRANSPARENT = 0x20, WS_EX_NOACTIVATE = 0x08000000;
        _window = new HwndSource(new HwndSourceParameters("GlassDeskBackdrop")
        {
            PositionX = screenPx.Left,
            PositionY = screenPx.Top,
            Width = screenPx.Right - screenPx.Left,
            Height = screenPx.Bottom - screenPx.Top,
            WindowStyle = WS_POPUP,
            ExtendedWindowStyle = WS_EX_NOREDIRECTIONBITMAP | WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE,
        });

        // Fenster darf Host-Backdrop-Pinsel benutzen (DWMWA_USE_HOSTBACKDROPBRUSH)
        int on = 1;
        Native.DwmSetWindowAttribute(_window.Handle, 17, ref on, sizeof(int));

        var unk = ((WinRT.IWinRTObject)comp).NativeObject.ThisPtr;
        var iid = typeof(ICompositorDesktopInterop).GUID;
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface(unk, ref iid, out var interopPtr));
        try
        {
            var interop = (ICompositorDesktopInterop)Marshal.GetObjectForIUnknown(interopPtr);
            Marshal.ThrowExceptionForHR(interop.CreateDesktopWindowTarget(_window.Handle, false, out var targetPtr));
            _target = DesktopWindowTarget.FromAbi(targetPtr);
            Marshal.Release(targetPtr);
        }
        finally { Marshal.Release(interopPtr); }

        _root = comp.CreateContainerVisual();
        _root.RelativeSizeAdjustment = Vector2.One;
        _target.Root = _root;
    }

    /// <summary>Setzt die Glasflächen (Pixel relativ zum Fenster, Eckenradius in Pixeln).</summary>
    public void SetShapes(IEnumerable<(float x, float y, float w, float h, float radius)> shapes)
    {
        var comp = Shared();
        var list = shapes.ToList();
        while (_shapes.Count > list.Count) { _root.Children.Remove(_shapes[^1].Sprite); _shapes.RemoveAt(_shapes.Count - 1); }
        while (_shapes.Count < list.Count)
        {
            var sprite = comp.CreateSpriteVisual();
            sprite.Brush = comp.CreateHostBackdropBrush();
            var geo = comp.CreateRoundedRectangleGeometry();
            sprite.Clip = comp.CreateGeometricClip(geo);
            _root.Children.InsertAtTop(sprite);
            _shapes.Add((sprite, geo));
        }
        for (int i = 0; i < list.Count; i++)
        {
            var (x, y, w, h, r) = list[i];
            var (sprite, geo) = _shapes[i];
            sprite.Offset = new Vector3(x, y, 0);
            sprite.Size = new Vector2(w, h);
            geo.Size = new Vector2(w, h);
            geo.CornerRadius = new Vector2(r, r);
        }
    }

    /// <summary>Zeigt das Glas direkt UNTER dem angegebenen Fenster – nie darüber.</summary>
    public void Show(nint directlyBelow)
    {
        _owner = directlyBelow;
        Place();
        // Windows kann die Reihenfolge später ändern (z. B. Klick auf den Schreibtisch). Dann läge das Glas
        // über dem Inhalt und man sähe nur noch Unschärfe. Deshalb wird die Lage laufend nachgezogen.
        if (_follow is null)
        {
            _follow = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
            _follow.Tick += (_, _) => Place();
            _follow.Start();
        }
    }

    private void Place()
    {
        if (_owner == 0) return;
        // Gehört das Glas zu einem Fenster, das weg ist, verschwindet es mit
        if (!Win.IsWindow(_owner) || !IsWindowVisible(_owner)) { Native.ShowWindow(_window.Handle, Win.SW_HIDE); return; }
        if (GetWindow(_owner, GW_HWNDNEXT) == _window.Handle && IsWindowVisible(_window.Handle)) return; // liegt schon richtig
        Win.SetWindowPos(_window.Handle, _owner, 0, 0, 0, 0, Win.SWP_NOMOVE | Win.SWP_NOSIZE | Win.SWP_NOACTIVATE | Win.SWP_SHOWWINDOW);
    }

    public void Dispose()
    {
        _follow?.Stop();
        _follow = null;
        try
        {
            _root.Children.RemoveAll();
            _shapes.Clear();
            _target.Dispose();
            _window.Dispose();
        }
        catch (Exception ex) { Log.Warn("Glasfläche konnte nicht sauber geschlossen werden", ex); }
    }
}
