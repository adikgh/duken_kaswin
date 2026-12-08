# Berik Duken касса: Release жинау және (Inno Setup бар болса) орнатқыш жасау.
# Қолдану:  .\build.ps1 -Version 0.1.0
param([string]$Version = "0.1.0")
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
if (-not $dotnet) { $dotnet = "C:\Program Files\dotnet\dotnet.exe" }

& $dotnet build "$root\src\BerikKassa\BerikKassa.csproj" -c Release -p:Version=$Version
if ($LASTEXITCODE) { exit $LASTEXITCODE }

$iscc = @("${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe", "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { Write-Host "Inno Setup 6 табылмады: тек bin\Release\net48 жиналды."; exit 0 }
$env:BERIK_VER = $Version
& $iscc "$root\installer\BerikKassa.iss"
