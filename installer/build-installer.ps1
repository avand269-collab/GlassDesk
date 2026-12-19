# Baut artifacts\installer\GlassDesk-Setup.exe (eine einzelne Datei).
$ErrorActionPreference = 'Stop'
$root = Resolve-Path "$PSScriptRoot\.."
Set-Location $root
$publish = Join-Path $root 'artifacts\publish'
$work = Join-Path $root 'artifacts\installer-work'
$out = Join-Path $root 'artifacts\installer'
foreach ($d in $publish, $work, $out) { if (Test-Path $d) { Remove-Item $d -Recurse -Force } }
New-Item -ItemType Directory -Force $publish, $work, $out | Out-Null

foreach ($project in 'src\GlassDesk.App', 'src\GlassDesk.Recovery') {
    dotnet publish $project -c Release --self-contained false -p:DebugType=none -o $publish -nologo -v q
    if ($LASTEXITCODE -ne 0) { throw "Publish fehlgeschlagen: $project" }
}
Get-ChildItem $publish -Filter *.pdb | Remove-Item -Force
Copy-Item (Join-Path $root 'LICENSE') (Join-Path $publish 'LICENSE.txt') -Force
Compress-Archive -Path "$publish\*" -DestinationPath "$work\app.zip" -CompressionLevel Optimal

dotnet publish installer\GlassDesk.Setup -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=false -p:DebugType=none -o $out -nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'Setup konnte nicht gebaut werden.' }
Get-ChildItem $out -Exclude 'GlassDesk-Setup.exe' | Remove-Item -Force
$target = Join-Path $out 'GlassDesk-Setup.exe'
"Installer: $target ($([math]::Round((Get-Item $target).Length / 1MB, 1)) MB)"

