using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using GlassDesk.Design.Controls;

namespace GlassDesk.App.Windows;

public enum AlertKind { Info, Warning, Error, Question }

/// <summary>
/// Hinweisfenster im Stil von macOS: Glas, Symbol oben, zentrierter Titel und Text, runde Knöpfe nebeneinander.
/// Ersetzt die grauen Windows-Meldungsfenster in GlassDesk.
/// </summary>
public sealed class MacAlert : GlassWindow
{
    private bool _confirmed;

    private MacAlert(string title, string message, string confirm, string? cancel, bool destructive, AlertKind kind, ImageSource? icon)
    {
        Title = title;
        ShowInSwitcher = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.Height;
        Width = 300;
        WindowCornerRadius = new CornerRadius(22);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Topmost = true;

        var root = new StackPanel { Margin = new Thickness(20, 22, 20, 18) };
        root.Children.Add(Symbol(kind, icon));
        root.Children.Add(new TextBlock
        {
            Text = title, FontWeight = FontWeights.Bold, FontSize = 13.5, TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0),
        });
        if (!string.IsNullOrWhiteSpace(message))
        {
            var body = new TextBlock { Text = message, FontSize = 11.5, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
            body.SetResourceReference(TextBlock.ForegroundProperty, "LabelSecondaryBrush");
            root.Children.Add(body);
        }

        // Wie in macOS 26: breite, runde Knöpfe untereinander – Hauptaktion oben, Abbrechen darunter
        var buttons = new StackPanel { Margin = new Thickness(0, 18, 0, 0) };
        var ok = new Button { Content = confirm, Height = 32, IsDefault = cancel is null || !destructive, HorizontalAlignment = HorizontalAlignment.Stretch };
        ok.SetResourceReference(StyleProperty, destructive ? "DestructiveButton" : "AccentButton");
        ok.Click += (_, _) => { _confirmed = true; Close(); };
        buttons.Children.Add(ok);
        if (cancel is not null)
        {
            var no = new Button { Content = cancel, Height = 32, IsCancel = true, IsDefault = destructive, Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Stretch };
            no.SetResourceReference(StyleProperty, "PushButton");
            no.Click += (_, _) => Close();
            buttons.Children.Add(no);
        }
        else ok.IsCancel = true;
        root.Children.Add(buttons);
        Content = root;

        // Fenster am Inhalt verschieben, Esc bricht ab
        MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) try { DragMove(); } catch (InvalidOperationException) { } };
        Loaded += (_, _) => (cancel is not null && destructive ? buttons.Children[1] : ok).Focus();
    }

    private static FrameworkElement Symbol(AlertKind kind, ImageSource? icon)
    {
        if (icon is not null) return new Image { Source = icon, Width = 56, Height = 56, HorizontalAlignment = HorizontalAlignment.Center };
        var (glyph, color) = kind switch
        {
            AlertKind.Warning => ("", Color.FromRgb(0xFF, 0x9F, 0x0A)),
            AlertKind.Error => ("", Color.FromRgb(0xFF, 0x45, 0x3A)),
            AlertKind.Question => ("", Color.FromRgb(0x0A, 0x84, 0xFF)),
            _ => ("", Color.FromRgb(0x0A, 0x84, 0xFF)),
        };
        return new Border
        {
            Width = 56, Height = 56, CornerRadius = new CornerRadius(14), HorizontalAlignment = HorizontalAlignment.Center,
            Background = new LinearGradientBrush(Color.FromArgb(0xFF, (byte)Math.Min(255, color.R + 40), (byte)Math.Min(255, color.G + 40), (byte)Math.Min(255, color.B + 40)), color, 90),
            Child = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 28, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
    }

    private static Window? OwnerFor(Window? owner)
    {
        owner ??= Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive && w is not MacAlert);
        return owner is { IsLoaded: true, IsVisible: true } ? owner : null;
    }

    private static bool ShowAlert(Window? owner, MacAlert alert)
    {
        owner = OwnerFor(owner);
        if (owner is not null) { alert.Owner = owner; alert.WindowStartupLocation = WindowStartupLocation.CenterOwner; }
        alert.ShowDialog();
        return alert._confirmed;
    }

    /// <summary>Frage mit zwei Knöpfen. true = bestätigt.</summary>
    public static bool Ask(Window? owner, string title, string message, string confirm, string cancel = "Abbrechen",
        bool destructive = false, AlertKind kind = AlertKind.Question, ImageSource? icon = null) =>
        ShowAlert(owner, new MacAlert(title, message, confirm, cancel, destructive, kind, icon));

    /// <summary>Hinweis mit einem Knopf.</summary>
    public static void Show(Window? owner, string title, string message, AlertKind kind = AlertKind.Info, ImageSource? icon = null) =>
        ShowAlert(owner, new MacAlert(title, message, "OK", null, false, kind, icon));
}
