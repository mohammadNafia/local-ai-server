<#
.SYNOPSIS
  Removes Local AI Server for the current user. Add -RemoveData to also delete downloaded models, paired devices and history.
#>
param([switch]$RemoveData)
$ErrorActionPreference = 'Continue'
$dest = Join-Path $env:LOCALAPPDATA 'Programs\LocalAIServer'
$data = Join-Path $env:LOCALAPPDATA 'LocalAIServer'

# stop the app and ONLY our own engine (never another llama.cpp or Ollama the user runs)
Get-Process LocalAIServer -ErrorAction SilentlyContinue | Stop-Process -Force
Get-Process llama-server -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$data*" } | Stop-Process -Force
Start-Sleep -Seconds 1

Remove-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'LocalAIServer' -ErrorAction SilentlyContinue
Remove-Item 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\LocalAIServer' -Recurse -ErrorAction SilentlyContinue
Remove-Item (Join-Path ([Environment]::GetFolderPath('Programs')) 'Local AI Server.lnk') -ErrorAction SilentlyContinue
Remove-Item (Join-Path ([Environment]::GetFolderPath('Desktop')) 'Local AI Server.lnk') -ErrorAction SilentlyContinue
if ($RemoveData) { Remove-Item -Recurse -Force $data -ErrorAction SilentlyContinue; Write-Host 'Models, devices and history removed.' }
else { Write-Host "Your models and settings were kept in $data (run with -RemoveData to delete them)." }

# the running script lives inside the folder: remove it a moment after this process exits
Start-Process cmd.exe -WindowStyle Hidden -ArgumentList "/c ping -n 3 127.0.0.1 >nul & rmdir /s /q `"$dest`""
Write-Host 'Local AI Server was removed. (The firewall rule "Local AI Server" can be deleted from Windows Defender Firewall.)'
