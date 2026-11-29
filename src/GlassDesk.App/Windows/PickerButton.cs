using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace GlassDesk.App.Windows;

/// <summary>Auswahlknopf wie auf dem Mac: zeigt den Wert und öffnet ein Glas-Menü.</summary>
public sealed class PickerButton : Button
{
    private readonly TextBlock _text = new() { VerticalAlignment = VerticalAlignment.Center };

    public PickerButton(IReadOnlyList<(string Label, string Value)> options, string selected, Action<string> changed)
    {
        SetResourceReference(StyleProperty, "PushButton");
        var chevron = new TextBlock { Text = "", FontFamily = new FontFamily("Segoe Fluent Icons"), FontSize = 9, Margin = new Thickness(8, 1, 0, 0), Opacity = 0.65, VerticalAlignment = VerticalAlignment.Center };
        Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { _text, chevron } };
        string current = selected;
        _text.Text = options.FirstOrDefault(o => o.Value == current).Label ?? current;
        Click += (_, _) =>
        {
            var menu = new ContextMenu { PlacementTarget = this, Placement = PlacementMode.Bottom };
            foreach (var (label, value) in options)
            {
                var item = new MenuItem { Header = label, IsCheckable = true, IsChecked = value == current };
                item.Click += (_, _) => { current = value; _text.Text = label; changed(value); };
                menu.Items.Add(item);
            }
            menu.IsOpen = true;
        };
    }
}
