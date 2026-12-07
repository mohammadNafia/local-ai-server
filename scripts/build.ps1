<#
.SYNOPSIS
  Builds everything and produces the installable Local AI Server package.

.DESCRIPTION
  1. Builds the dashboard (DASHBOARD -> BACKEND/src/Api/wwwroot).
  2. Runs all .NET tests (skip with -SkipTests).
  3. Publishes the Local Hub as a self-contained Windows x64 app (no .NET install needed) to artifacts/LocalAIServer.
  4. Optionally bundles the pinned llama.cpp engine zip for offline installs (-BundleEngine; checksum verified).
  5. Zips the package to artifacts/LocalAIServer-win-x64.zip.
  6. Publishes the one-file download artifacts/Miles-Setup.exe: double-click it and it installs itself (the cloud image builds the same file).

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File scripts/build.ps1
  powershell -ExecutionPolicy Bypass -File scripts/build.ps1 -BundleEngine -SkipTests
#>
param([switch]$SkipTests, [switch]$BundleEngine)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

Write-Host '== Dashboard' -ForegroundColor Cyan
Push-Location DASHBOARD
if (-not (Test-Path node_modules)) { npm ci; if ($LASTEXITCODE) { throw 'npm ci failed' } }
npm run build; if ($LASTEXITCODE) { throw 'dashboard build failed' }
Pop-Location

if (-not $SkipTests) {
  Write-Host '== Tests' -ForegroundColor Cyan
  dotnet test LocalAiServer.slnx -c Release; if ($LASTEXITCODE) { throw 'tests failed' }
}

Write-Host '== Publish Local Hub (self-contained win-x64)' -ForegroundColor Cyan
$out = Join-Path $root 'artifacts/LocalAIServer'
if (Test-Path $out) { Remove-Item -Recurse -Force $out }
dotnet publish LOCAL-HUB/src/Hub -c Release -r win-x64 --self-contained true -o $out; if ($LASTEXITCODE) { throw 'publish failed' }
Copy-Item scripts/install.ps1, scripts/uninstall.ps1 $out

if ($BundleEngine) {
  Write-Host '== Bundling the pinned engine for offline installs' -ForegroundColor Cyan
  $catalog = Get-Content BACKEND/catalog/models.json -Raw | ForEach-Object { $_ -replace '(?m)^\s*//.*$', '' } | ConvertFrom-Json
  $engine = $catalog.engines | Where-Object platform -eq 'win-x64'
  $zipName = Split-Path $engine.downloadUrl -Leaf
  New-Item -ItemType Directory -Force (Join-Path $out 'engine') | Out-Null
  $dest = Join-Path $out "engine/$zipName"
  Invoke-WebRequest $engine.downloadUrl -OutFile $dest
  $hash = (Get-FileHash $dest -Algorithm SHA256).Hash.ToLower()
  if ($hash -ne $engine.sha256) { Remove-Item $dest; throw "engine checksum mismatch ($hash)" }
}

$zip = Join-Path $root 'artifacts/LocalAIServer-win-x64.zip'
if (Test-Path $zip) { Remove-Item $zip }
Compress-Archive -Path "$out/*" -DestinationPath $zip
Write-Host '== Single-file download (Miles-Setup.exe)' -ForegroundColor Cyan
$single = Join-Path $root 'artifacts/single'
if (Test-Path $single) { Remove-Item -Recurse -Force $single }
dotnet publish LOCAL-HUB/src/Hub -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeAllContentForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true -p:DebugType=none -o $single; if ($LASTEXITCODE) { throw 'single-file publish failed' }
Move-Item -Force (Join-Path $single 'LocalAIServer.exe') (Join-Path $root 'artifacts/Miles-Setup.exe')
Remove-Item -Recurse -Force $single
Write-Host "Done: $zip and artifacts/Miles-Setup.exe" -ForegroundColor Green
