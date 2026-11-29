using System.Windows.Input;
using System.Windows.Interop;
using GlassDesk.Interop;

namespace GlassDesk.App.Shell;

/// <summary>Globale Tastenkombinationen über ein unsichtbares Nachrichtenfenster.</summary>
public sealed class HotkeyManager : IDisposable
{
    private const int WM_HOTKEY = 0x0312;
    private const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_SHIFT = 0x4, MOD_WIN = 0x8, MOD_NOREPEAT = 0x4000;

    private readonly HwndSource _source;
    private readonly Dictionary<int, Action> _handlers = new();
    private int _nextId = 0x4710;

    public HotkeyManager()
    {
        _source = new HwndSource(new HwndSourceParameters("GlassDeskHotkeys")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0,
            ParentWindow = new nint(-3), // HWND_MESSAGE
        });
        _source.AddHook(WndProc);
    }

    private readonly Dictionary<string, int> _named = new();

    public void Unregister(string name)
    {
        if (!_named.Remove(name, out int id)) return;
        Native.UnregisterHotKey(_source.Handle, id);
        _handlers.Remove(id);
    }

    public bool Register(ModifierKeys modifiers, Key key, Action handler, string? name = null)
    {
        uint mods = MOD_NOREPEAT;
        if (modifiers.HasFlag(ModifierKeys.Alt)) mods |= MOD_ALT;
        if (modifiers.HasFlag(ModifierKeys.Control)) mods |= MOD_CONTROL;
        if (modifiers.HasFlag(ModifierKeys.Shift)) mods |= MOD_SHIFT;
        if (modifiers.HasFlag(ModifierKeys.Windows)) mods |= MOD_WIN;

        int id = _nextId++;
        if (!Native.RegisterHotKey(_source.Handle, id, mods, (uint)KeyInterop.VirtualKeyFromKey(key))) return false;
        _handlers[id] = handler;
        if (name is not null) _named[name] = id;
        return true;
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && _handlers.TryGetValue((int)wParam, out var action))
        {
            handled = true;
            action();
        }
        return 0;
    }

    public void Dispose()
    {
        foreach (var id in _handlers.Keys) Native.UnregisterHotKey(_source.Handle, id);
        _handlers.Clear();
        _source.RemoveHook(WndProc);
        _source.Dispose();
    }
}
