#!/usr/bin/env pwsh
<#
.SYNOPSIS
  Start Interaction Intelligence: the backend (Development, http://localhost:5340) and the
  frontend dev server (http://localhost:5290). Ctrl+C stops both.

.PARAMETER Local
  Local mode: no sign-in, a single owner account, this computer only.

.PARAMETER NoInstall
  Don't run npm install even if packages are missing or out of date.

.EXAMPLE
  ./start.ps1
  ./start.ps1 -Local
#>
param([switch]$Local, [switch]$NoInstall)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$be = Join-Path $root 'backend/InteractionIntel.Api'
$fe = Join-Path $root 'frontend'

if (-not (Test-Path (Join-Path $be 'appsettings.json'))) {
  Copy-Item (Join-Path $be 'appsettings.example.json') (Join-Path $be 'appsettings.json')
  Write-Host 'Created backend/InteractionIntel.Api/appsettings.json from the example - put your AI keys there.'
}
# Install on first run, and again when package.json changed since (a regenerated app).
$installed = Join-Path $fe 'node_modules/.package-lock.json'
if (-not $NoInstall -and (-not (Test-Path $installed) -or
    (Get-Item (Join-Path $fe 'package.json')).LastWriteTime -gt (Get-Item $installed -Force).LastWriteTime)) {
  Push-Location $fe
  try { npm install } finally { Pop-Location }
}

$env:ASPNETCORE_ENVIRONMENT = 'Development'
if ($Local) { $env:LocalMode__Enabled = 'true' }

# The launch profile binds http://localhost:5340 in Development.
$backend = Start-Process -FilePath 'dotnet' -NoNewWindow -PassThru `
  -ArgumentList @('run', '--project', $be, '--launch-profile', 'InteractionIntel.Api')
try {
  Push-Location $fe
  npm run dev
}
finally {
  Pop-Location
  if ($backend -and -not $backend.HasExited) {
    # dotnet run starts the app as a child process: stop the whole tree.
    if ($IsWindows -or $env:OS -eq 'Windows_NT') { & taskkill /PID $backend.Id /T /F | Out-Null }
    else { & pkill -TERM -P $backend.Id; Stop-Process -Id $backend.Id -ErrorAction SilentlyContinue }
  }
}
