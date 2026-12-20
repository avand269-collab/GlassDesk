using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace GlassDesk.App.Services;

/// <summary>Alle Regler lassen sich mit gedrückter Maustaste irgendwo auf der Spur ziehen, nicht nur am Knopf.</summary>
public static class SliderDrag
{
    public static void Register()
    {
        EventManager.RegisterClassHandler(typeof(Slider), UIElement.PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler(OnDown), true);
        EventManager.RegisterClassHandler(typeof(Slider), UIElement.PreviewMouseMoveEvent, new MouseEventHandler(OnMove), true);
        EventManager.RegisterClassHandler(typeof(Slider), UIElement.PreviewMouseLeftButtonUpEvent, new MouseButtonEventHandler(OnUp), true);
    }

    private static void OnDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Slider s || e.OriginalSource is DependencyObject d && FindThumb(d)) return;
        SetFromPoint(s, e);
        s.CaptureMouse();
        e.Handled = true;
    }

    private static void OnMove(object sender, MouseEventArgs e)
    {
        if (sender is Slider s && s.IsMouseCaptured && e.LeftButton == MouseButtonState.Pressed) SetFromPoint(s, e);
    }

    private static void OnUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is Slider s && s.IsMouseCaptured) s.ReleaseMouseCapture();
    }

    private static bool FindThumb(DependencyObject d)
    {
        for (var x = d; x is not null && x is not Slider; x = System.Windows.Media.VisualTreeHelper.GetParent(x))
            if (x is Thumb) return true;
        return false;
    }

    private static void SetFromPoint(Slider s, MouseEventArgs e)
    {
        if (s.Template.FindName("PART_Track", s) is not Track track || track.ActualWidth <= 0 && track.ActualHeight <= 0) return;
        double v = track.ValueFromPoint(e.GetPosition(track));
        if (!double.IsNaN(v)) s.Value = Math.Clamp(v, s.Minimum, s.Maximum);
    }
}
