# Builds the release files into dist\:
#   FaborLens-Setup-<version>.exe      the installer
#   FaborLens-<version>-portable.zip   the same files without an installer
#   SHA256SUMS.txt                           checksums of both
#
# Usage:   powershell -ExecutionPolicy Bypass -File .\scripts\build-release.ps1 -Version 1.0.0
# Needs:   the .NET 8 SDK, and Inno Setup 6 (winget install JRSoftware.InnoSetup)

param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^\d+\.\d+\.\d+$')]
    [string]$Version
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$dist = Join-Path $root 'dist'
$publish = Join-Path $dist 'publish'

if (Test-Path $dist) { Remove-Item $dist -Recurse -Force }

# Self-contained, so users do not need to install .NET. ReadyToRun makes it start faster.
dotnet publish (Join-Path $root 'src\FaborLens\FaborLens.csproj') -c Release -r win-x64 --self-contained true `
    -p:PublishReadyToRun=true -p:Version=$Version -p:DebugType=none -o $publish
if ($LASTEXITCODE -ne 0) { throw 'The build failed.' }

# Find the Inno Setup compiler.
$iscc = (Get-Command iscc.exe -ErrorAction SilentlyContinue).Source
if (-not $iscc) {
    $candidates = @(
        (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'),
        (Join-Path $env:ProgramFiles 'Inno Setup 6\ISCC.exe'),
        (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe')
    )
    $iscc = $candidates | Where-Object { Test-Path $_ } | Select-Object -First 1
}
if (-not $iscc) { throw 'Inno Setup 6 was not found. Install it with: winget install JRSoftware.InnoSetup' }

& $iscc "/DAppVersion=$Version" (Join-Path $root 'installer\FaborLens.iss')
if ($LASTEXITCODE -ne 0) { throw 'Building the installer failed.' }

$zip = Join-Path $dist "FaborLens-$Version-portable.zip"
Compress-Archive -Path (Join-Path $publish '*') -DestinationPath $zip

$setup = Join-Path $dist "FaborLens-Setup-$Version.exe"
$sums = foreach ($file in @($setup, $zip)) {
    '{0}  {1}' -f (Get-FileHash $file -Algorithm SHA256).Hash.ToLower(), (Split-Path $file -Leaf)
}
Set-Content -Path (Join-Path $dist 'SHA256SUMS.txt') -Value $sums -Encoding ascii

Write-Host ''
Write-Host "Release files are in $dist"
$sums | ForEach-Object { Write-Host $_ }
