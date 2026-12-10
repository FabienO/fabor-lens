# For developers: builds Fabor Lens from source and installs it for the current user, with a Start menu shortcut.
# Run from the repository folder:   powershell -ExecutionPolicy Bypass -File .\scripts\install-from-source.ps1
#
# Settings live in %LOCALAPPDATA%\FaborLens, outside the install folder, so updating
# never touches them.

$ErrorActionPreference = 'Stop'
$target = Join-Path $env:LOCALAPPDATA 'Programs\FaborLens'

Get-Process FaborLens -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500

dotnet publish (Join-Path (Split-Path -Parent $PSScriptRoot) "src\FaborLens\FaborLens.csproj") -c Release -o $target
if ($LASTEXITCODE -ne 0) { throw 'The build failed. Fix the errors above and run this again.' }

$exe = Join-Path $target 'FaborLens.exe'
$shortcut = Join-Path ([Environment]::GetFolderPath('Programs')) 'Fabor Lens.lnk'
$shell = New-Object -ComObject WScript.Shell
$link = $shell.CreateShortcut($shortcut)
$link.TargetPath = $exe
$link.WorkingDirectory = $target
$link.IconLocation = $exe
$link.Save()

Write-Host "Installed to $target"
Write-Host 'Start it from the Start menu: Fabor Lens'
Start-Process $exe
