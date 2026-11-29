using GlassDesk.Core;
using GlassDesk.Design.Controls;
using GlassDesk.Design.Theming;

namespace GlassDesk.App.Windows;

public partial class GlassTestWindow : GlassWindow
{
    public GlassTestWindow()
    {
        InitializeComponent();
        UpdateInfo();
        ThemeManager.Changed += OnChanged;
        Closed += (_, _) => ThemeManager.Changed -= OnChanged;
    }

    private void OnChanged(object? sender, EventArgs e) => UpdateInfo();

    private void UpdateInfo() => MaterialInfo.Text = "Material: " + ThemeManager.Material switch
    {
        GlassMaterial.Blur => "Klar",
        GlassMaterial.Acrylic => "Acryl",

        _ => "Deckend",
    };
}
