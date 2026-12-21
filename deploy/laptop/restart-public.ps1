<#
  Stops the whole demo (Caddy, tunnel, API, web) and starts it again for the public address, with database setup.
  Everything printed is also saved in deploy\laptop\out\restart.log, so a problem can be read from that file afterwards.

    .\deploy\laptop\restart-public.ps1            stop, then start-public.ps1 -Setup
    .\deploy\laptop\restart-public.ps1 -Build     the same, and rebuild the app first
#>
param([switch]$Build)
$Here = Split-Path -Parent $MyInvocation.MyCommand.Path
$OutDir = Join-Path $Here 'out'
if (-not (Test-Path $OutDir)) { New-Item -ItemType Directory -Path $OutDir | Out-Null }
$Log = Join-Path $OutDir 'restart.log'

Start-Transcript -Path $Log -Force | Out-Null
try {
  Write-Host ('== restart-public.ps1 at ' + (Get-Date -Format 's')) -ForegroundColor Cyan
  Write-Host '== Stopping everything that is running'
  & (Join-Path $Here 'stop-public.ps1')

  $startArgs = @{ Setup = $true }
  if ($Build) { $startArgs.Build = $true }
  Write-Host '== Starting the public demo (with database setup)'
  & (Join-Path $Here 'start-public.ps1') @startArgs
  Write-Host ('== start-public.ps1 finished with exit code ' + $LASTEXITCODE)
} finally {
  Stop-Transcript | Out-Null
}
