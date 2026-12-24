# GravityShift Self-Contained WinUI 3 Release Publisher (PUBLIC_OSS)
param(
    [string]$OutputDir = "publish\win-x64-release"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$proj = Join-Path $root "AntigravityAccountSwitcher\AntigravityAccountSwitcher.csproj"
$binRel = Join-Path $root "AntigravityAccountSwitcher\bin\x64\Release\net10.0-windows10.0.19041.0\win-x64"
$outFull = Join-Path $root $OutputDir

if (Test-Path $outFull) { Remove-Item $outFull -Recurse -Force }

Write-Host "Publishing GravityShift (PUBLIC_OSS, win-x64, self-contained)..." -ForegroundColor Cyan
dotnet publish $proj -c Release -r win-x64 -p:Platform=x64 --self-contained true `
    -p:PublishSingleFile=false -p:PublishReadyToRun=false `
    -p:DebugType=none -p:DebugSymbols=false -o $outFull

if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed!" }

# Ensure unpackaged WinUI 3 XBF & Assets are present beside GravityShift.exe
foreach ($f in @("App.xbf", "MainWindow.xbf")) {
    $srcFile = Join-Path $binRel $f
    if (Test-Path $srcFile) { Copy-Item $srcFile $outFull -Force }
}
foreach ($dir in @("Assets", "Controls", "Themes", "Views")) {
    $srcDir = Join-Path $binRel $dir
    if (Test-Path $srcDir) { Copy-Item $srcDir (Join-Path $outFull $dir) -Recurse -Force }
}

Copy-Item (Join-Path $root "LICENSE") $outFull -Force

Write-Host "Release bundle ready: $outFull" -ForegroundColor Green
