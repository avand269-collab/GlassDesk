using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GlassDesk.Core;
using Microsoft.Win32;

namespace GlassDesk.App.Services;

/// <summary>
/// Nutzungsbedingungen: GlassDesk startet erst, wenn sie angenommen wurden.
/// Die Zustimmung kommt aus dem Setup (Deinstallations-Eintrag) oder aus dem Dialog beim ersten Start.
/// Wird abgelehnt, beendet sich GlassDesk, bevor irgendetwas an Windows verändert wird.
/// </summary>
public static class Terms
{
    /// <summary>Bei geänderten Bedingungen erhöhen – dann muss neu zugestimmt werden.</summary>
    public const string Version = "1";
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\GlassDesk";
    private static string AcceptedFile => Path.Combine(AppPaths.RoamingDir, "terms-accepted.txt");

    public static bool IsAccepted()
    {
        try
        {
            if ((Registry.CurrentUser.OpenSubKey(UninstallKey)?.GetValue("TermsAccepted") as string)?.StartsWith(Version + "|") == true) return true;
            return File.Exists(AcceptedFile) && File.ReadAllText(AcceptedFile).StartsWith(Version + "|");
        }
        catch (Exception) { return false; }
    }

    private static void Accept()
    {
        Directory.CreateDirectory(AppPaths.RoamingDir);
        File.WriteAllText(AcceptedFile, $"{Version}|{DateTime.Now:O}");
        Log.Info($"Nutzungsbedingungen (Fassung {Version}) angenommen.");
    }

    public static string Text(bool english)
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(english ? "Terms.txt" : "Nutzungsbedingungen.txt");
        return s is null ? "" : new StreamReader(s).ReadToEnd();
    }

    /// <summary>Fragt nach, falls nötig. Gibt false zurück, wenn abgelehnt wurde.</summary>
    public static bool EnsureAccepted(bool english)
    {
        if (IsAccepted()) return true;
        bool accepted = false;
        var fg = new SolidColorBrush(Color.FromRgb(0xF5, 0xF5, 0xF7));
        var dim = new SolidColorBrush(Color.FromRgb(0xA0, 0xA0, 0xA8));
        var box = new TextBox
        {
            Text = Text(english), IsReadOnly = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Background = new SolidColorBrush(Color.FromRgb(0x2C, 0x2C, 0x32)), Foreground = fg, BorderThickness = new Thickness(0),
            Padding = new Thickness(12), FontSize = 12.5, Margin = new Thickness(0, 10, 0, 12),
        };
        var check = new CheckBox
        {
            Content = english ? "I have read the terms of use and accept them." : "Ich habe die Nutzungsbedingungen gelesen und stimme ihnen zu.",
            Foreground = fg, Margin = new Thickness(0, 0, 0, 14),
        };
        Button Btn(string text, bool primary) => new()
        {
            Content = text, MinWidth = 120, Height = 34, Padding = new Thickness(16, 0, 16, 0), Margin = new Thickness(10, 0, 0, 0),
            Background = primary ? new SolidColorBrush(Color.FromRgb(0x0A, 0x84, 0xFF)) : new SolidColorBrush(Color.FromRgb(0x3A, 0x3A, 0x42)),
            Foreground = Brushes.White, BorderThickness = new Thickness(0),
        };
        var decline = Btn(english ? "Decline" : "Ablehnen", false);
        var accept = Btn(english ? "Accept" : "Zustimmen", true);
        accept.IsEnabled = false;
        check.Checked += (_, _) => accept.IsEnabled = true;
        check.Unchecked += (_, _) => accept.IsEnabled = false;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { decline, accept } };
        var title = new TextBlock { Text = english ? "Terms of use" : "Nutzungsbedingungen", FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = fg };
        var sub = new TextBlock { Text = english ? "GlassDesk only starts after you accept them." : "GlassDesk startet erst, wenn du zustimmst.", Foreground = dim, Margin = new Thickness(0, 2, 0, 0) };
        var root = new DockPanel { Margin = new Thickness(22) };
        DockPanel.SetDock(title, Dock.Top);
        DockPanel.SetDock(sub, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        DockPanel.SetDock(check, Dock.Bottom);
        root.Children.Add(title);
        root.Children.Add(sub);
        root.Children.Add(buttons);
        root.Children.Add(check);
        root.Children.Add(box);
        var window = new Window
        {
            Title = "GlassDesk", Width = 620, Height = 620, WindowStartupLocation = WindowStartupLocation.CenterScreen, ResizeMode = ResizeMode.NoResize,
            Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x1E, 0x22)), Content = root, FontFamily = new FontFamily("Segoe UI"), Topmost = true,
        };
        accept.Click += (_, _) => { accepted = true; window.Close(); };
        decline.Click += (_, _) => window.Close();
        window.ShowDialog();
        if (accepted) Accept();
        else Log.Info("Nutzungsbedingungen abgelehnt – GlassDesk wird nicht gestartet.");
        return accepted;
    }
}
