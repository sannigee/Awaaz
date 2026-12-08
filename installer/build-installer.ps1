# Builds dist\Awaaz-Setup-<version>.exe: publishes the app (self-contained Release) and compiles Awaaz.iss.
# Urdu fast is taken from %LOCALAPPDATA%\Awaaz\models on this computer; Urdu accurate is downloaded by the app.
# -Iscc gives the Inno Setup compiler when it is not installed in the usual place, for example a portable copy
# (innosetup-6.x.exe /PORTABLE=1 /CURRENTUSER /DIR=<folder>).
param([string]$Iscc)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$app = Join-Path $root 'dist\app'

if (Test-Path $app) { Remove-Item $app -Recurse -Force }
dotnet publish (Join-Path $root 'src\Awaaz.Desktop\Awaaz.Desktop.csproj') -c Release -r win-x64 --self-contained true -o $app
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed' }

$redist = Join-Path $root 'dist\redist\MicrosoftEdgeWebview2Setup.exe'
if (-not (Test-Path $redist)) {
    New-Item -ItemType Directory -Force (Split-Path $redist) | Out-Null
    Invoke-WebRequest 'https://go.microsoft.com/fwlink/p/?LinkId=2124703' -OutFile $redist -UseBasicParsing
}

if (-not $Iscc) {
    $Iscc = @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe") |
        Where-Object { Test-Path $_ } | Select-Object -First 1
}
if (-not $Iscc -or -not (Test-Path $Iscc)) { throw 'Inno Setup 6 not found: winget install JRSoftware.InnoSetup, or pass -Iscc' }
& $Iscc (Join-Path $PSScriptRoot 'Awaaz.iss')
if ($LASTEXITCODE -ne 0) { throw 'ISCC failed' }
