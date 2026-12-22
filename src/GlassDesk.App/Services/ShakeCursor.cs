using System.IO;
using System.Windows.Threading;
using GlassDesk.App.Shell;
using GlassDesk.Interop;

namespace GlassDesk.App.Services;

/// <summary>
/// macOS-Effekt "Maus schütteln": Der Zeiger wächst weich und schrumpft danach weich zurück.
/// Liest nur die Mausposition (kein Hook, nichts wird in Programme geladen) und pausiert im Vollbild.
/// </summary>
public sealed class ShakeCursor : IDisposable
{
    private const double BaseSize = 32, BigSize = 104;
    private static readonly TimeSpan Idle = TimeSpan.FromMilliseconds(40), Resting = TimeSpan.FromMilliseconds(120), Animating = TimeSpan.FromMilliseconds(16);
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = Idle };
    private readonly Queue<DateTime> _flips = new();
    private int _lastX, _lastY, _direction, _travel, _applied;
    private DateTime _lastMove;
    private double _size = BaseSize;
    private DateTime _lastShake;

    public ShakeCursor() => _timer.Tick += (_, _) => Tick();

    public void Update()
    {
        if (App.Settings.Features.ShakeToFindCursor) _timer.Start();
        else { _timer.Stop(); Reset(); }
    }

    private void Tick()
    {
        if (ShellHost.Current?.AnyFullscreen == true) { Reset(); _timer.Interval = TimeSpan.FromSeconds(1); return; }
        if (!Win.GetCursorPos(out var p)) return;
        int dx = p.X - _lastX;
        _lastX = p.X;
        var now = DateTime.Now;
        if (dx != 0 || p.Y != _lastY) _lastMove = now;
        _lastY = p.Y;
        int dir = Math.Sign(dx);
        if (dir != 0 && dir == _direction) _travel += Math.Abs(dx);
        else if (dir != 0)
        {
            if (_travel > 70) _flips.Enqueue(now);
            _direction = dir;
            _travel = Math.Abs(dx);
        }
        while (_flips.Count > 0 && (now - _flips.Peek()).TotalMilliseconds > 650) _flips.Dequeue();
        if (_flips.Count >= 4) _lastShake = now;

        bool shaking = (now - _lastShake).TotalMilliseconds < 260;
        double target = shaking ? BigSize : BaseSize;
        if (_applied == 0 && !shaking) { SetPace(now - _lastMove > TimeSpan.FromSeconds(1) ? Resting : Idle); return; } // ruht die Maus, seltener nachsehen

        _timer.Interval = Animating;
        // Wachsen geht zügig, Schrumpfen läuft bewusst langsamer und weich aus
        _size += (target - _size) * (shaking ? 0.22 : 0.11);
        if (!shaking && _size - BaseSize < 1.5) { Reset(); return; }
        int rounded = (int)Math.Round(_size / 2) * 2;
        if (rounded != _applied) Apply(rounded);
    }

    private void SetPace(TimeSpan pace) { if (_timer.Interval != pace) _timer.Interval = pace; }

    private void Apply(int size)
    {
        var file = CursorTheme.IsActive() ? CursorTheme.ArrowFile : WindowsSettings.ReadCursors().GetValueOrDefault("Arrow");
        if (!string.IsNullOrEmpty(file) && File.Exists(file) && ShellNative.SetArrowCursor(file, size)) _applied = size;
    }

    private void Reset()
    {
        _flips.Clear();
        _size = BaseSize;
        _timer.Interval = Idle;
        if (_applied == 0) return;
        _applied = 0;
        ShellNative.ReloadCursors();
    }

    public void Dispose() { _timer.Stop(); Reset(); }
}
