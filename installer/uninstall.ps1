# Entfernt GlassDesk. Windows wird zuerst wiederhergestellt; deine Dateien, Icons und Einstellungen bleiben.
# Removes GlassDesk. Windows is restored first; your files, icons and settings stay.
Add-Type -AssemblyName System.Windows.Forms
$target = $PSScriptRoot
$key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\GlassDesk'
$lang = (Get-ItemProperty $key -Name Language -ErrorAction SilentlyContinue).Language
$T = if ($lang -eq 'en') {
    @{ Ask = 'Really uninstall GlassDesk?'; Done = 'GlassDesk has been removed. Windows is back to its original state.' }
} else {
    @{ Ask = 'GlassDesk wirklich deinstallieren?'; Done = 'GlassDesk wurde entfernt. Windows ist wieder im Originalzustand.' }
}
if ([System.Windows.Forms.MessageBox]::Show($T.Ask, 'GlassDesk', 'YesNo', 'Question') -ne 'Yes') { exit 0 }
try { $ev = [Threading.EventWaitHandle]::OpenExisting('Local\GlassDesk.Shutdown'); [void]$ev.Set(); $ev.Dispose() } catch {}
for ($i = 0; $i -lt 40 -and (Get-Process GlassDesk -ErrorAction SilentlyContinue); $i++) { Start-Sleep -Milliseconds 200 }
Start-Process "$target\GlassDesk.Recovery.exe" -ArgumentList '--restore-windows' -Wait -ErrorAction SilentlyContinue
Remove-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name GlassDesk -ErrorAction SilentlyContinue
Remove-Item (Join-Path ([Environment]::GetFolderPath('Programs')) 'GlassDesk') -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item $key -Recurse -Force -ErrorAction SilentlyContinue
# Programmordner erst nach dem Ende dieses Skripts entfernen / remove the program folder after this script ends
Start-Process cmd.exe -WindowStyle Hidden -ArgumentList "/c timeout /t 2 >nul & rmdir /s /q `"$target`""
[void][System.Windows.Forms.MessageBox]::Show($T.Done, 'GlassDesk')
