<#
.SYNOPSIS
  Installs Local AI Server for the current Windows user (no administrator rights needed, except for the optional firewall rule).

.DESCRIPTION
  - Copies the app to %LOCALAPPDATA%\Programs\LocalAIServer
  - Creates Start menu and Desktop shortcuts
  - Registers "Local AI Server" in Settings > Apps (uninstall runs uninstall.ps1)
  - Adds a Windows Firewall rule so phones on the Wi-Fi can reach the server (asks for administrator approval once;
    without it Windows shows its own "Allow access" prompt the first time the app starts)
  - Starts the app

  Data (models, devices, settings) lives separately in %LOCALAPPDATA%\LocalAIServer and is kept across reinstalls.

.EXAMPLE
  Right-click install.ps1 > Run with PowerShell   (from the unzipped package folder)
#>
param([switch]$FirewallOnly, [switch]$NoLaunch)
$ErrorActionPreference = 'Stop'
$dest = Join-Path $env:LOCALAPPDATA 'Programs\LocalAIServer'
$exe = Join-Path $dest 'LocalAIServer.exe'

function Add-FirewallRule {
  $name = 'Local AI Server'
  netsh advfirewall firewall delete rule name="$name" | Out-Null
  netsh advfirewall firewall add rule name="$name" dir=in action=allow program="$exe" enable=yes profile=any protocol=tcp localport=47800 | Out-Null
  netsh advfirewall firewall add rule name="$name (discovery)" dir=in action=allow program="$exe" enable=yes profile=any protocol=udp localport=5353 | Out-Null
  Write-Host 'Firewall rule added: devices on your network can reach the server.' -ForegroundColor Green
}

if ($FirewallOnly) { Add-FirewallRule; exit 0 }

$src = $PSScriptRoot
if (-not (Test-Path (Join-Path $src 'LocalAIServer.exe'))) { throw 'Run install.ps1 from the unzipped Local AI Server folder.' }
Get-Process LocalAIServer -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe } | Stop-Process -Force
New-Item -ItemType Directory -Force $dest | Out-Null
Copy-Item -Recurse -Force (Join-Path $src '*') $dest

$shell = New-Object -ComObject WScript.Shell
foreach ($lnk in @((Join-Path ([Environment]::GetFolderPath('Programs')) 'Local AI Server.lnk'), (Join-Path ([Environment]::GetFolderPath('Desktop')) 'Local AI Server.lnk'))) {
  $s = $shell.CreateShortcut($lnk); $s.TargetPath = $exe; $s.WorkingDirectory = $dest; $s.Description = 'Local AI Server'; $s.Save()
}

$key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\LocalAIServer'
New-Item -Force $key | Out-Null
Set-ItemProperty $key DisplayName 'Local AI Server'
Set-ItemProperty $key DisplayVersion '1.0.0'
Set-ItemProperty $key Publisher 'Local AI Server (university project)'
Set-ItemProperty $key DisplayIcon $exe
Set-ItemProperty $key InstallLocation $dest
Set-ItemProperty $key UninstallString "powershell.exe -NoProfile -ExecutionPolicy Bypass -File `"$dest\uninstall.ps1`""
Set-ItemProperty $key NoModify 1 -Type DWord
Set-ItemProperty $key NoRepair 1 -Type DWord

$admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if ($admin) { Add-FirewallRule }
else {
  Write-Host 'Asking Windows for permission to let devices on your network connect (firewall rule)...'
  try { Start-Process powershell -Verb RunAs -Wait -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`" -FirewallOnly" }
  catch { Write-Warning 'Firewall rule skipped. Windows will ask to "Allow access" when the app first starts: choose Allow.' }
}

Write-Host "Installed to $dest" -ForegroundColor Green
if (-not $NoLaunch) { Start-Process $exe }
