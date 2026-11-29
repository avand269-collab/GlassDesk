using System.Diagnostics;
using System.Reflection;

// Packt die Installationsdateien in einen Temp-Ordner aus und startet die Installation.
var dir = Path.Combine(Path.GetTempPath(), "GlassDeskSetup_" + Guid.NewGuid().ToString("N")[..8]);
Directory.CreateDirectory(dir);
try
{
    var asm = Assembly.GetExecutingAssembly();
    foreach (var name in asm.GetManifestResourceNames())
    {
        using var input = asm.GetManifestResourceStream(name)!;
        using var output = File.Create(Path.Combine(dir, name));
        input.CopyTo(output);
    }
    using var p = Process.Start(new ProcessStartInfo("powershell.exe",
        $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{Path.Combine(dir, "install.ps1")}\"") { UseShellExecute = false, CreateNoWindow = true })!;
    p.WaitForExit();
    return p.ExitCode;
}
finally
{
    try { Directory.Delete(dir, true); } catch (Exception) { }
}
