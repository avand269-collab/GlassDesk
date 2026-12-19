using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using Microsoft.Win32;

namespace GlassDesk.Setup;

/// <summary>
/// GlassDesk-Installation für den aktuellen Benutzer.
/// Alles passiert hier im Programm selbst: keine Skripte, keine versteckten Konsolen, keine Adminrechte.
/// Es wird nur in den eigenen Ordner (%LocalAppData%\Programs\GlassDesk), ins Startmenü und in den
/// Uninstall-Eintrag des Benutzers geschrieben.
/// </summary>
internal static class Program
{
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\GlassDesk";
    private const string Version = "0.7.2-beta";

    [STAThread]
    private static int Main()
    {
        Application.EnableVisualStyles();
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);

        var lang = LanguageDialog.Ask();
        if (lang is null) return 0;
        var t = Texts.For(lang);

        try
        {
            if (!HasDesktopRuntime())
            {
                Info(t.NoRuntime, MessageBoxIcon.Warning);
                return 1;
            }
            if (!Ask(t.Beta)) return 0;

            string target = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "GlassDesk");
            StopRunningGlassDesk();

            // Alte Version im eigenen Programmordner ersetzen
            if (Directory.Exists(target))
                foreach (var entry in new DirectoryInfo(target).EnumerateFileSystemInfos())
                {
                    if (entry is DirectoryInfo d) d.Delete(recursive: true); else entry.Delete();
                }
            Directory.CreateDirectory(target);

            using (var zip = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.zip")
                             ?? throw new InvalidOperationException("Installationsdaten fehlen."))
            using (var archive = new ZipArchive(zip, ZipArchiveMode.Read))
                archive.ExtractToDirectory(target, overwriteFiles: true);

            CreateShortcuts(target, t);
            RegisterUninstall(target, lang);

            if (Ask(t.Done)) Process.Start(new ProcessStartInfo(Path.Combine(target, "GlassDesk.exe")) { UseShellExecute = true, WorkingDirectory = target })?.Dispose();
            return 0;
        }
        catch (Exception ex)
        {
            Info($"{t.Failed}\n{ex.Message}", MessageBoxIcon.Error);
            return 1;
        }
    }

    private static bool HasDesktopRuntime()
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet", "shared", "Microsoft.WindowsDesktop.App");
        return Directory.Exists(dir) && Directory.EnumerateDirectories(dir, "10.*").Any();
    }

    /// <summary>Eine laufende Version bitten, sich zu beenden (dabei stellt sie Windows selbst wieder her).</summary>
    private static void StopRunningGlassDesk()
    {
        try
        {
            using var ev = EventWaitHandle.OpenExisting(@"Local\GlassDesk.Shutdown");
            ev.Set();
        }
        catch (WaitHandleCannotBeOpenedException) { return; }
        for (int i = 0; i < 40 && Process.GetProcessesByName("GlassDesk").Length > 0; i++) Thread.Sleep(200);
    }

    private static void CreateShortcuts(string target, Texts t)
    {
        string menu = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "GlassDesk");
        if (Directory.Exists(menu)) foreach (var old in Directory.EnumerateFiles(menu, "*.lnk")) File.Delete(old);
        Directory.CreateDirectory(menu);
        Shortcut(Path.Combine(menu, "GlassDesk.lnk"), Path.Combine(target, "GlassDesk.exe"), target);
        Shortcut(Path.Combine(menu, t.Recovery + ".lnk"), Path.Combine(target, "GlassDesk.Recovery.exe"), target);
    }

    private static void Shortcut(string link, string exe, string workDir)
    {
        var type = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("Verknüpfungen nicht möglich.");
        dynamic shell = Activator.CreateInstance(type)!;
        try
        {
            dynamic s = shell.CreateShortcut(link);
            s.TargetPath = exe;
            s.WorkingDirectory = workDir;
            s.Save();
        }
        finally { System.Runtime.InteropServices.Marshal.ReleaseComObject(shell); }
    }

    private static void RegisterUninstall(string target, string lang)
    {
        using var key = Registry.CurrentUser.CreateSubKey(UninstallKey);
        key.SetValue("DisplayName", "GlassDesk (Beta)");
        key.SetValue("DisplayVersion", Version);
        key.SetValue("Publisher", "Avand");
        key.SetValue("InstallLocation", target);
        key.SetValue("DisplayIcon", Path.Combine(target, "GlassDesk.exe"));
        key.SetValue("URLInfoAbout", "https://github.com/avand269-collab/GlassDesk");
        key.SetValue("Language", lang);
        key.SetValue("UninstallString", $"\"{Path.Combine(target, "GlassDesk.Recovery.exe")}\" --uninstall");
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
    }

    private static bool Ask(string text) => MessageBox.Show(text, "GlassDesk", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
    private static void Info(string text, MessageBoxIcon icon) => MessageBox.Show(text, "GlassDesk", MessageBoxButtons.OK, icon);
}

internal sealed record Texts(string NoRuntime, string Beta, string Done, string Failed, string Recovery)
{
    public static Texts For(string lang) => lang == "en"
        ? new("GlassDesk needs the free .NET 10 Desktop Runtime from Microsoft.\n\nPlease install it and run this setup again:\nhttps://dotnet.microsoft.com/download/dotnet/10.0",
              "GlassDesk is a beta version and not finished yet.\nThe GlassDesk interface itself is currently in German only.\n\nWhen GlassDesk exits, Windows is set back exactly the way it was. Emergency exit at any time: Ctrl+Alt+Shift+Q\n\nInstall now?",
              "GlassDesk has been installed.\n\nStart it now?\n\nEmergency exit at any time: Ctrl+Alt+Shift+Q",
              "The installation failed:",
              "GlassDesk Recovery")
        : new("GlassDesk braucht die kostenlose .NET 10 Desktop Runtime von Microsoft.\n\nBitte installiere sie und starte das Setup danach erneut:\nhttps://dotnet.microsoft.com/download/dotnet/10.0",
              "GlassDesk ist eine Beta-Version und noch nicht fertig.\n\nBeim Beenden wird Windows wieder genau so eingestellt wie vorher. Not-Aus jederzeit: Strg+Alt+Shift+Q\n\nJetzt installieren?",
              "GlassDesk wurde installiert.\n\nJetzt starten?\n\nNot-Aus jederzeit: Strg+Alt+Shift+Q",
              "Die Installation ist fehlgeschlagen:",
              "GlassDesk Wiederherstellung");
}

/// <summary>Kleines Fenster: Deutsch oder English.</summary>
internal static class LanguageDialog
{
    public static string? Ask()
    {
        string? lang = null;
        using var form = new Form
        {
            Text = "GlassDesk Setup",
            StartPosition = FormStartPosition.CenterScreen,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
            ClientSize = new Size(360, 150),
            Font = new Font("Segoe UI", 10),
            AutoScaleMode = AutoScaleMode.Dpi,
            Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!),
        };
        form.Controls.Add(new Label { Text = "Sprache wählen\nChoose your language", Bounds = new Rectangle(20, 16, 320, 48) });
        var de = new Button { Text = "Deutsch", Bounds = new Rectangle(20, 84, 150, 40) };
        var en = new Button { Text = "English", Bounds = new Rectangle(190, 84, 150, 40) };
        de.Click += (_, _) => { lang = "de"; form.Close(); };
        en.Click += (_, _) => { lang = "en"; form.Close(); };
        form.Controls.Add(de);
        form.Controls.Add(en);
        form.AcceptButton = de;
        form.ShowDialog();
        return lang;
    }
}
