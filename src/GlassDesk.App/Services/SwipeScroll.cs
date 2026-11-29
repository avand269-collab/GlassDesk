using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace GlassDesk.App.Services;

/// <summary>
/// Wischen nach links und rechts: mit gedrückter Maus ziehen (läuft weich aus),
/// Touchpad oder Seitenrad, Shift+Mausrad. Man muss keine Pfeile oder Balken mehr treffen.
/// </summary>
public sealed class SwipeScroll
{
    private const double StartDistance = 8;
    private readonly ScrollViewer _view;
    private Point _down;
    private double _startOffset, _target, _velocity, _lastX;
    private DateTime _lastTime;
    private bool _pressed, _dragging, _animating;
    private TimeSpan _lastFrame;

    private SwipeScroll(ScrollViewer view, bool drag)
    {
        _view = view;
        if (drag)
        {
            view.AddHandler(UIElement.PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler(OnDown), true);
            view.AddHandler(UIElement.PreviewMouseMoveEvent, new MouseEventHandler(OnMove), true);
            view.AddHandler(UIElement.PreviewMouseLeftButtonUpEvent, new MouseButtonEventHandler(OnUp), true);
        }
        view.PreviewMouseWheel += OnWheel;
        view.LostMouseCapture += (_, _) => { if (_dragging) Release(); };
        view.Unloaded += (_, _) => Stop();
    }

    /// <param name="drag">false, wenn Ziehen dort schon etwas anderes bedeutet (z. B. Dateien auswählen).</param>
    public static SwipeScroll Attach(ScrollViewer view, bool drag = true) => new(view, drag);

    /// <summary>Ist diese Mausbewegung ein seitliches Wischen (und kein Klick)?</summary>
    public static bool IsSwipe(Vector moved) => Math.Abs(moved.X) >= StartDistance && Math.Abs(moved.X) >= Math.Abs(moved.Y);

    /// <summary>Für Touchpad und Seitenrad (WM_MOUSEHWHEEL).</summary>
    public void Nudge(double delta) => ScrollTo((_animating ? _target : _view.HorizontalOffset) + delta);

    private static bool OnScrollBar(object source)
    {
        for (var d = source as DependencyObject; d is Visual; d = VisualTreeHelper.GetParent(d))
            if (d is ScrollBar or TextBox) return true;
        return false;
    }

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        if (_view.ScrollableWidth <= 0 || OnScrollBar(e.OriginalSource)) return;
        Stop();
        _pressed = true;
        _down = e.GetPosition(_view);
        _lastX = _down.X;
        _lastTime = DateTime.Now;
        _startOffset = _view.HorizontalOffset;
        _velocity = 0;
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        if (!_pressed) return;
        if (e.LeftButton != MouseButtonState.Pressed) { _pressed = false; return; }
        var p = e.GetPosition(_view);
        double dx = p.X - _down.X;
        if (!_dragging)
        {
            if (!IsSwipe(p - _down)) return;
            _dragging = true;
            _view.CaptureMouse();
        }
        _view.ScrollToHorizontalOffset(_startOffset - dx);
        var now = DateTime.Now;
        double dt = Math.Max(0.001, (now - _lastTime).TotalSeconds);
        _velocity = _velocity * 0.6 + (_lastX - p.X) / dt * 0.4;
        _lastX = p.X;
        _lastTime = now;
        e.Handled = true;
    }

    private void OnUp(object sender, MouseButtonEventArgs e)
    {
        _pressed = false;
        if (!_dragging) return;
        e.Handled = true;
        Release();
    }

    private void Release()
    {
        _dragging = false;
        if (_view.IsMouseCaptured) _view.ReleaseMouseCapture();
        if ((DateTime.Now - _lastTime).TotalMilliseconds < 90) ScrollTo(_view.HorizontalOffset + _velocity * 0.28);
    }

    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        bool shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        bool onlySideways = _view.VerticalScrollBarVisibility == ScrollBarVisibility.Disabled && !InnerScrollsDown(e.OriginalSource);
        if (_view.ScrollableWidth <= 0 || !(shift || onlySideways)) return;
        Nudge(-e.Delta * 0.9);
        e.Handled = true;
    }

    /// <summary>Liegt die Maus über einer Liste, die selbst nach unten scrollen kann (z. B. eine Spalte)?</summary>
    private bool InnerScrollsDown(object source)
    {
        for (var d = source as DependencyObject; d is Visual && !ReferenceEquals(d, _view); d = VisualTreeHelper.GetParent(d))
            if (d is ScrollViewer { ScrollableHeight: > 0 }) return true;
        return false;
    }

    private void ScrollTo(double offset)
    {
        _target = Math.Clamp(offset, 0, _view.ScrollableWidth);
        if (_animating) return;
        _animating = true;
        _lastFrame = TimeSpan.Zero;
        CompositionTarget.Rendering += OnFrame;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        // Unabhängig von der Bildrate: gleich schnell auf 60 und 240 Hz
        var time = ((RenderingEventArgs)e).RenderingTime;
        if (time == _lastFrame) return;
        double dt = _lastFrame == TimeSpan.Zero ? 1 / 120.0 : Math.Clamp((time - _lastFrame).TotalSeconds, 0.001, 0.05);
        _lastFrame = time;
        double now = _view.HorizontalOffset, next = now + (_target - now) * (1 - Math.Exp(-dt * 11));
        if (Math.Abs(_target - next) < 0.6) { next = _target; Stop(); }
        _view.ScrollToHorizontalOffset(next);
    }

    private void Stop()
    {
        if (!_animating) return;
        _animating = false;
        CompositionTarget.Rendering -= OnFrame;
    }
}
