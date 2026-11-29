using System.Runtime.InteropServices;

namespace GlassDesk.Interop;

/// <summary>
/// Ereignisse über Fenster im ganzen System (erstellt, geschlossen, minimiert, Vordergrund).
/// Ereignisgesteuert statt ständigem Abfragen – keine Last im Leerlauf.
/// Muss auf einem Thread mit Nachrichtenschleife (UI-Thread) erstellt werden.
/// </summary>
public sealed class WinEvents : IDisposable
{
    public const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
    public const uint EVENT_SYSTEM_MOVESIZEEND = 0x000B;
    public const uint EVENT_SYSTEM_MINIMIZESTART = 0x0016;
    public const uint EVENT_SYSTEM_MINIMIZEEND = 0x0017;
    public const uint EVENT_OBJECT_CREATE = 0x8000;
    public const uint EVENT_OBJECT_DESTROY = 0x8001;
    public const uint EVENT_OBJECT_SHOW = 0x8002;
    public const uint EVENT_OBJECT_HIDE = 0x8003;
    public const uint EVENT_OBJECT_NAMECHANGE = 0x800C;
    public const uint EVENT_OBJECT_CLOAKED = 0x8017;
    public const uint EVENT_OBJECT_UNCLOAKED = 0x8018;

    private const uint WINEVENT_OUTOFCONTEXT = 0, WINEVENT_SKIPOWNPROCESS = 2;

    public delegate void Handler(uint eventType, nint hwnd, int idObject, int idChild);

    private delegate void WinEventProc(nint hook, uint eventType, nint hwnd, int idObject, int idChild, uint thread, uint time);

    [DllImport("user32.dll")]
    private static extern nint SetWinEventHook(uint min, uint max, nint module, WinEventProc proc, uint pid, uint thread, uint flags);

    [DllImport("user32.dll")]
    private static extern bool UnhookWinEvent(nint hook);

    private readonly List<nint> _hooks = new();
    private readonly WinEventProc _proc; // Referenz halten, sonst sammelt der GC den Delegaten ein
    private readonly Handler _handler;

    public WinEvents(Handler handler, bool skipOwnProcess = true)
    {
        _handler = handler;
        _proc = (_, e, h, obj, child, _, _) => _handler(e, h, obj, child);
        uint flags = WINEVENT_OUTOFCONTEXT | (skipOwnProcess ? WINEVENT_SKIPOWNPROCESS : 0);
        Hook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, 0);
        Hook(EVENT_SYSTEM_MINIMIZESTART, EVENT_SYSTEM_MINIMIZEEND, flags);
        Hook(EVENT_SYSTEM_MOVESIZEEND, EVENT_SYSTEM_MOVESIZEEND, flags);
        Hook(EVENT_OBJECT_CREATE, EVENT_OBJECT_HIDE, flags);
        Hook(EVENT_OBJECT_NAMECHANGE, EVENT_OBJECT_NAMECHANGE, flags);
        Hook(EVENT_OBJECT_CLOAKED, EVENT_OBJECT_UNCLOAKED, flags);
    }

    private void Hook(uint min, uint max, uint flags)
    {
        var h = SetWinEventHook(min, max, 0, _proc, 0, 0, flags);
        if (h != 0) _hooks.Add(h);
    }

    public void Dispose()
    {
        foreach (var h in _hooks) UnhookWinEvent(h);
        _hooks.Clear();
    }
}
