using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace GlassDesk.Design.Controls;

/// <summary>
/// Glasfläche innerhalb eines Fensters (Widgets, Kacheln, Dock).
/// Ist <see cref="BackdropSource"/> gesetzt (z. B. das Hintergrundbild), wird genau der
/// Ausschnitt dahinter weichgezeichnet – wie "Liquid Glass" auf dem Mac.
/// </summary>
public class GlassPanel : ContentControl
{
    static GlassPanel()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(GlassPanel), new FrameworkPropertyMetadata(typeof(GlassPanel)));
    }

    public static readonly DependencyProperty CornerRadiusProperty = DependencyProperty.Register(
        nameof(CornerRadius), typeof(CornerRadius), typeof(GlassPanel),
        new PropertyMetadata(new CornerRadius(18), (d, _) => ((GlassPanel)d).UpdateClip()));

    public static readonly DependencyProperty HasShadowProperty = DependencyProperty.Register(
        nameof(HasShadow), typeof(bool), typeof(GlassPanel), new PropertyMetadata(false));

    public static readonly DependencyProperty BackdropSourceProperty = DependencyProperty.Register(
        nameof(BackdropSource), typeof(Visual), typeof(GlassPanel),
        new PropertyMetadata(null, (d, _) => ((GlassPanel)d).BuildBackdrop()));

    public static readonly DependencyProperty BackdropBlurRadiusProperty = DependencyProperty.Register(
        nameof(BackdropBlurRadius), typeof(double), typeof(GlassPanel),
        new PropertyMetadata(36.0, (d, _) => ((GlassPanel)d).BuildBackdrop()));

    /// <summary>Vorberechnetes, weiches Hintergrundbild – viel sparsamer als BackdropSource.</summary>
    public static readonly DependencyProperty BackdropImageProperty = DependencyProperty.Register(
        nameof(BackdropImage), typeof(ImageSource), typeof(GlassPanel),
        new PropertyMetadata(null, (d, _) => ((GlassPanel)d).BuildBackdrop()));

    public ImageSource? BackdropImage { get => (ImageSource?)GetValue(BackdropImageProperty); set => SetValue(BackdropImageProperty, value); }

    /// <summary>Fläche, die das BackdropImage abdeckt (normalerweise das ganze Hintergrundbild).</summary>
    public FrameworkElement? BackdropArea { get; set; }

    public CornerRadius CornerRadius { get => (CornerRadius)GetValue(CornerRadiusProperty); set => SetValue(CornerRadiusProperty, value); }
    public bool HasShadow { get => (bool)GetValue(HasShadowProperty); set => SetValue(HasShadowProperty, value); }
    public Visual? BackdropSource { get => (Visual?)GetValue(BackdropSourceProperty); set => SetValue(BackdropSourceProperty, value); }
    public double BackdropBlurRadius { get => (double)GetValue(BackdropBlurRadiusProperty); set => SetValue(BackdropBlurRadiusProperty, value); }

    private Grid? _host;
    private VisualBrush? _brush;
    private ImageBrush? _imageBrush;
    private Rect _lastViewbox;
    private LiquidGlassEffect? _liquid;
    private bool _builtLiquid;

    public GlassPanel()
    {
        SizeChanged += (_, _) => UpdateClip();
        Unloaded += (_, _) => { LayoutUpdated -= OnLayoutUpdated; Theming.ThemeManager.Changed -= OnThemeChanged; };
        Loaded += (_, _) =>
        {
            Theming.ThemeManager.Changed -= OnThemeChanged;
            Theming.ThemeManager.Changed += OnThemeChanged;
            if (_brush is not null || _imageBrush is not null) { LayoutUpdated -= OnLayoutUpdated; LayoutUpdated += OnLayoutUpdated; }
        };
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        if (_builtLiquid != Theming.ThemeManager.LiquidGlass) BuildBackdrop();
        else FitLiquid();
    }

    private void FitLiquid() => _liquid?.Fit(ActualWidth, ActualHeight, CornerRadius.TopLeft);

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _host = GetTemplateChild("PART_BackdropHost") as Grid;
        BuildBackdrop();
        UpdateClip();
    }

    private void BuildBackdrop()
    {
        if (_host is null) return;
        _host.Children.Clear();
        LayoutUpdated -= OnLayoutUpdated;
        _brush = null;
        _imageBrush = null;
        _liquid = null;
        _builtLiquid = Theming.ThemeManager.LiquidGlass;
        _lastViewbox = Rect.Empty;
        if (BackdropImage is not null && BackdropArea is not null)
        {
            _imageBrush = new ImageBrush(BackdropImage) { ViewboxUnits = BrushMappingMode.RelativeToBoundingBox, Stretch = Stretch.Fill };
            _liquid = LiquidGlassEffect.TryCreate();
            FitLiquid();
            _host.Children.Add(new Rectangle { Fill = _imageBrush, IsHitTestVisible = false, Effect = _liquid });
            LayoutUpdated += OnLayoutUpdated;
            OnLayoutUpdated(this, EventArgs.Empty);
            return;
        }
        if (BackdropSource is null) return;

        double pad = BackdropBlurRadius;
        _brush = new VisualBrush(BackdropSource)
        {
            ViewboxUnits = BrushMappingMode.Absolute,
            Stretch = Stretch.Fill,
            AutoLayoutContent = false,
        };
        _host.Children.Add(new Rectangle
        {
            Fill = _brush,
            Margin = new Thickness(-pad),
            IsHitTestVisible = false,
            Effect = new BlurEffect { Radius = pad, KernelType = KernelType.Gaussian, RenderingBias = RenderingBias.Performance },
        });
        LayoutUpdated += OnLayoutUpdated;
        OnLayoutUpdated(this, EventArgs.Empty);
    }

    private void OnLayoutUpdated(object? sender, EventArgs e)
    {
        if (_imageBrush is not null && BackdropArea is { ActualWidth: > 0 } area && IsVisible)
        {
            try
            {
                var o = TransformToVisual(area).Transform(new Point(0, 0));
                var box = new Rect(o.X / area.ActualWidth, o.Y / area.ActualHeight, ActualWidth / area.ActualWidth, ActualHeight / area.ActualHeight);
                if (box != _lastViewbox) { _imageBrush.Viewbox = box; _lastViewbox = box; }
            }
            catch (InvalidOperationException) { }
            return;
        }
        if (_brush is null || BackdropSource is not Visual src || !IsVisible) return;
        try
        {
            var origin = TransformToVisual(src).Transform(new Point(0, 0));
            double pad = BackdropBlurRadius;
            var vb = new Rect(origin.X - pad, origin.Y - pad, ActualWidth + 2 * pad, ActualHeight + 2 * pad);
            if (vb != _lastViewbox)
            {
                _brush.Viewbox = vb;
                _lastViewbox = vb;
            }
        }
        catch (InvalidOperationException)
        {
            // Kein gemeinsamer Vorfahre (z. B. während des Entladens) – ignorieren.
        }
    }

    private void UpdateClip()
    {
        if (_host is null || ActualWidth <= 0) return;
        double r = CornerRadius.TopLeft;
        _host.Clip = new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight), r, r);
        FitLiquid();
    }
}
