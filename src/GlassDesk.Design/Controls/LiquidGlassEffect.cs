using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Media3D;
using GlassDesk.Core;
using GlassDesk.Design.Theming;

namespace GlassDesk.Design.Controls;

/// <summary>Grafikkarten-Effekt für Liquid Glass: Linsenbrechung, Farbsaum und Lichtkanten.</summary>
public sealed class LiquidGlassEffect : ShaderEffect
{
    private static PixelShader? _shader;
    private static bool _failed;

    public static readonly DependencyProperty InputProperty = RegisterPixelShaderSamplerProperty("Input", typeof(LiquidGlassEffect), 0);
    public static readonly DependencyProperty ShapeProperty = DependencyProperty.Register(nameof(Shape), typeof(Point4D), typeof(LiquidGlassEffect),
        new UIPropertyMetadata(new Point4D(100, 100, 20, 12), PixelShaderConstantCallback(0)));
    public static readonly DependencyProperty LookProperty = DependencyProperty.Register(nameof(Look), typeof(Point4D), typeof(LiquidGlassEffect),
        new UIPropertyMetadata(new Point4D(3.5, 0.85, 0.35, 1.2), PixelShaderConstantCallback(1)));

    public Brush Input { get => (Brush)GetValue(InputProperty); set => SetValue(InputProperty, value); }
    public Point4D Shape { get => (Point4D)GetValue(ShapeProperty); set => SetValue(ShapeProperty, value); }
    public Point4D Look { get => (Point4D)GetValue(LookProperty); set => SetValue(LookProperty, value); }

    private LiquidGlassEffect(PixelShader shader)
    {
        PixelShader = shader;
        UpdateShaderValue(InputProperty);
        UpdateShaderValue(ShapeProperty);
        UpdateShaderValue(LookProperty);
    }

    /// <summary>null, wenn der Effekt ausgeschaltet oder nicht ladbar ist – dann bleibt normales Glas.</summary>
    public static LiquidGlassEffect? TryCreate()
    {
        if (!ThemeManager.LiquidGlass || ThemeManager.Material == GlassMaterial.Solid || _failed) return null;
        try
        {
            if (_shader is null)
            {
                var shader = new PixelShader { UriSource = new Uri("pack://application:,,,/GlassDesk.Design;component/Shaders/LiquidGlass.ps", UriKind.Absolute) };
                shader.Freeze();
                _shader = shader;
            }
            return new LiquidGlassEffect(_shader);
        }
        catch (Exception ex)
        {
            _failed = true;
            Log.Warn("Liquid-Glass-Effekt nicht verfügbar", ex);
            return null;
        }
    }

    /// <summary>Passt Brechung und Licht an Größe und Form der Fläche an.</summary>
    public void Fit(double width, double height, double radius)
    {
        double s = ThemeManager.LiquidStrength;
        var shape = new Point4D(Math.Max(1, width), Math.Max(1, height), radius, Math.Min(16, Math.Min(width, height) * 0.12) * s);
        if (shape != Shape) Shape = shape;
        var look = new Point4D(2 + 1.2 * s, 0.35 + 0.3 * s, 0.22, 1.06 + 0.06 * s);
        if (look != Look) Look = look;
    }
}
