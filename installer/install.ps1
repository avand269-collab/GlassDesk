# GlassDesk-Installation für den aktuellen Benutzer (keine Adminrechte, keine Systemänderungen).
# GlassDesk installer for the current user (no admin rights, no system changes).
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
[System.Windows.Forms.Application]::EnableVisualStyles()

# ---------- Sprache wählen / choose language ----------
function Select-Language {
    $form = New-Object System.Windows.Forms.Form
    $form.Text = 'GlassDesk Setup'
    $form.StartPosition = 'CenterScreen'
    $form.FormBorderStyle = 'FixedDialog'
    $form.MaximizeBox = $false; $form.MinimizeBox = $false
    $form.ClientSize = New-Object System.Drawing.Size(360, 150)
    $form.Font = New-Object System.Drawing.Font('Segoe UI', 10)
    $label = New-Object System.Windows.Forms.Label
    $label.Text = "Sprache wählen`nChoose your language"
    $label.SetBounds(20, 16, 320, 48)
    $form.Controls.Add($label)
    $script:lang = $null
    $de = New-Object System.Windows.Forms.Button; $de.Text = 'Deutsch'; $de.SetBounds(20, 84, 150, 40)
    $en = New-Object System.Windows.Forms.Button; $en.Text = 'English'; $en.SetBounds(190, 84, 150, 40)
    $de.Add_Click({ $script:lang = 'de'; $form.Close() })
    $en.Add_Click({ $script:lang = 'en'; $form.Close() })
    $form.Controls.AddRange(@($de, $en))
    $form.AcceptButton = $de
    $form.TopMost = $true
    [void]$form.ShowDialog()
    return $script:lang
}

$lang = Select-Language
if (-not $lang) { exit 0 }   # Fenster geschlossen = abbrechen / closed = cancel

$T = @{
    de = @{
        NoRuntime = "GlassDesk braucht die kostenlose .NET 10 Desktop Runtime von Microsoft.`n`nBitte installiere sie und starte das Setup danach erneut:`nhttps://dotnet.microsoft.com/download/dotnet/10.0"
        Beta      = "GlassDesk ist eine Beta-Version und noch nicht fertig.`n`nBeim Beenden wird Windows wieder genau so eingestellt wie vorher. Not-Aus jederzeit: Strg+Alt+Shift+Q`n`nJetzt installieren?"
        Done      = "GlassDesk wurde installiert.`n`nJetzt starten?`n`nNot-Aus jederzeit: Strg+Alt+Shift+Q"
        Failed    = "Die Installation ist fehlgeschlagen:"
        Recovery  = 'GlassDesk Wiederherstellung'
    }
    en = @{
        NoRuntime = "GlassDesk needs the free .NET 10 Desktop Runtime from Microsoft.`n`nPlease install it and run this setup again:`nhttps://dotnet.microsoft.com/download/dotnet/10.0"
        Beta      = "GlassDesk is a beta version and not finished yet.`nThe GlassDesk interface itself is currently in German only.`n`nWhen GlassDesk exits, Windows is set back exactly the way it was. Emergency exit at any time: Ctrl+Alt+Shift+Q`n`nInstall now?"
        Done      = "GlassDesk has been installed.`n`nStart it now?`n`nEmergency exit at any time: Ctrl+Alt+Shift+Q"
        Failed    = "The installation failed:"
        Recovery  = 'GlassDesk Recovery'
    }
}[$lang]

function Ask($t) { [System.Windows.Forms.MessageBox]::Show($t, 'GlassDesk', 'YesNo', 'Question') -eq 'Yes' }
function Info($t, $icon = 'Information') { [void][System.Windows.Forms.MessageBox]::Show($t, 'GlassDesk', 'OK', $icon) }

try {
    $runtime = Get-ChildItem "$env:ProgramFiles\dotnet\shared\Microsoft.WindowsDesktop.App" -Directory -Filter '10.*' -ErrorAction SilentlyContinue
    if (-not $runtime) { Info $T.NoRuntime 'Warning'; exit 1 }
    if (-not (Ask $T.Beta)) { exit 0 }

    $target = Join-Path $env:LOCALAPPDATA 'Programs\GlassDesk'
    # Eine laufende Version sauber beenden (stellt dabei Windows wieder her)
    try { $ev = [Threading.EventWaitHandle]::OpenExisting('Local\GlassDesk.Shutdown'); [void]$ev.Set(); $ev.Dispose() } catch {}
    for ($i = 0; $i -lt 40 -and (Get-Process GlassDesk -ErrorAction SilentlyContinue); $i++) { Start-Sleep -Milliseconds 200 }

    if (Test-Path $target) { Get-ChildItem $target -Force | Remove-Item -Recurse -Force }
    New-Item -ItemType Directory -Force $target | Out-Null
    Expand-Archive -Path (Join-Path $PSScriptRoot 'app.zip') -DestinationPath $target -Force
    Copy-Item (Join-Path $PSScriptRoot 'uninstall.ps1') $target -Force

    $menu = Join-Path ([Environment]::GetFolderPath('Programs')) 'GlassDesk'
    if (Test-Path $menu) { Get-ChildItem $menu -Filter *.lnk | Remove-Item -Force }
    New-Item -ItemType Directory -Force $menu | Out-Null
    $wsh = New-Object -ComObject WScript.Shell
    foreach ($s in @(
        @{ N = 'GlassDesk'; T = "$target\GlassDesk.exe" },
        @{ N = $T.Recovery; T = "$target\GlassDesk.Recovery.exe" })) {
        $l = $wsh.CreateShortcut((Join-Path $menu "$($s.N).lnk")); $l.TargetPath = $s.T; $l.WorkingDirectory = $target; $l.Save()
    }

    $key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\GlassDesk'
    New-Item $key -Force | Out-Null
    Set-ItemProperty $key DisplayName 'GlassDesk (Beta)'
    Set-ItemProperty $key DisplayVersion '0.7.0-beta'
    Set-ItemProperty $key Publisher 'GlassDesk'
    Set-ItemProperty $key InstallLocation $target
    Set-ItemProperty $key DisplayIcon "$target\GlassDesk.exe"
    Set-ItemProperty $key Language $lang
    Set-ItemProperty $key UninstallString "powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$target\uninstall.ps1`""
    Set-ItemProperty $key NoModify 1 -Type DWord
    Set-ItemProperty $key NoRepair 1 -Type DWord

    if (Ask $T.Done) { Start-Process "$target\GlassDesk.exe" }
}
catch { Info "$($T.Failed)`n$($_.Exception.Message)" 'Error'; exit 1 }
