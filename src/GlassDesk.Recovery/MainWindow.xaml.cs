using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using GlassDesk.Core;

namespace GlassDesk.Recovery;

public partial class MainWindow : Window
{
    private sealed record ResultRow(string Icon, Brush Color, string Name, string Message);

    private readonly ObservableCollection<ResultRow> _rows = new();

    public MainWindow()
    {
        InitializeComponent();
        ResultList.ItemsSource = _rows;
        ShowSnapshot();
    }

    private void ShowSnapshot()
    {
        var s = WindowsStateService.Load();
        if (s is null)
        {
            SnapshotInfo.Text = "Es wurde noch kein Originalzustand gesichert. Farbmodus und Transparenz bleiben daher unverändert; alle anderen Schritte funktionieren.";
            return;
        }
        static string Onoff(int? v, string on, string off) => v is null ? "unbekannt" : v == 0 ? off : on;
        SnapshotInfo.Text =
            $"Originalzustand gesichert am {s.CapturedAt:dd.MM.yyyy, HH:mm} Uhr\n" +
            $"Transparenzeffekte: {Onoff(s.EnableTransparency, "an", "aus")}   ·   " +
            $"App-Modus: {Onoff(s.AppsUseLightTheme, "hell", "dunkel")}   ·   " +
            $"Windows-Modus: {Onoff(s.SystemUsesLightTheme, "hell", "dunkel")}   ·   " +
            $"Taskleiste autom. ausblenden: {(s.TaskbarAutoHide is null ? "unbekannt" : s.TaskbarAutoHide.Value ? "an" : "aus")}";
    }

    private async void Run_Click(object sender, RoutedEventArgs e)
    {
        if (ChkExplorer.IsChecked == true)
        {
            var answer = MessageBox.Show(this,
                "Der Windows-Explorer wird kurz beendet und neu gestartet. Offene Explorer-Fenster werden dabei geschlossen (es gehen keine Dateien verloren).\n\nFortfahren?",
                "Explorer neu starten", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes) return;
        }

        var choices = new RecoveryChoices
        {
            StopApp = ChkStop.IsChecked == true,
            ShowTaskbar = ChkTaskbar.IsChecked == true,
            RestoreTaskbarAutoHide = ChkAutoHide.IsChecked == true,
            RestoreThemeSettings = ChkTheme.IsChecked == true,
            RemoveAutostart = ChkAutostart.IsChecked == true,
            ResetSettings = ChkSettings.IsChecked == true,
            RestoreCursors = ChkCursors.IsChecked == true,
            RestartExplorer = ChkExplorer.IsChecked == true,
        };

        RunButton.IsEnabled = false;
        _rows.Clear();
        Status.Text = "Läuft …";

        var ok = (Brush)FindResource("Ok");
        var bad = (Brush)FindResource("Bad");
        var results = await Task.Run(() => RecoveryRunner.Run(choices, r =>
            Dispatcher.Invoke(() => _rows.Add(new ResultRow(r.Success ? "✓" : "✗", r.Success ? ok : bad, r.Name, r.Message)))));

        int failed = results.Count(r => !r.Success);
        Status.Text = failed == 0 ? "Fertig – alles erfolgreich." : $"Fertig – {failed} Schritt(e) fehlgeschlagen.";
        RunButton.IsEnabled = true;
    }

    private void Logs_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.LogDir);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppPaths.LogDir}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Log-Ordner", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
