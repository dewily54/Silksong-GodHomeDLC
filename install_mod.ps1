# SPDX-License-Identifier: MPL-2.0
param(
    [string]$SilksongContentDir = "C:\XboxGames\Hollow Knight- Silksong\Content"
)

$ErrorActionPreference = "Stop"

$bepInExDir = Join-Path $SilksongContentDir "BepInEx"
if (-not (Test-Path $bepInExDir)) {
    Write-Host "HATA: '$bepInExDir' bulunamadi!" -ForegroundColor Red
    Write-Host "Once BepInEx 5 (x64 Mono) veya BepInExPack for Silksong paketini '$SilksongContentDir' icine cikarin." -ForegroundColor Yellow
    exit 1
}

$buildDir = Join-Path $PSScriptRoot "bin\Release\netstandard2.1"
dotnet build (Join-Path $PSScriptRoot "SilkSongGodHome.csproj") -c Release "-p:SilksongDir=$SilksongContentDir"
if ($LASTEXITCODE -ne 0) { throw "Derleme basarisiz." }
$files = @("SilkSongGodHome.dll")
foreach ($file in $files) {
    if (-not (Test-Path -LiteralPath (Join-Path $buildDir $file) -PathType Leaf)) {
        throw "Eksik dosya: $file"
    }
}
$plugins = Join-Path $bepInExDir "plugins"
$targetDir = Join-Path $plugins "SilkSongGodHome"
# Update a legacy flat installation in place to avoid loading two copies.
if (Test-Path -LiteralPath (Join-Path $plugins "SilkSongGodHome.dll")) {
    if (Test-Path -LiteralPath (Join-Path $targetDir "SilkSongGodHome.dll")) {
        throw "Iki SilkSongGodHome.dll bulundu. Tek kopya birakin."
    }
    $targetDir = $plugins
}
New-Item -ItemType Directory -Path $targetDir -Force | Out-Null
foreach ($file in $files) {
    Copy-Item -LiteralPath (Join-Path $buildDir $file) -Destination $targetDir -Force
}

Write-Host "Muzik ve gecis efektlerini iceren SilkSongGodHome.dll guncellendi." -ForegroundColor Green
Write-Host "  $targetDir" -ForegroundColor Cyan
