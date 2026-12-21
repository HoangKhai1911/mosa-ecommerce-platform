<# Stops Caddy, the Cloudflare Tunnel and the demo (API + web) started by start-public.ps1. #>
param([int]$CaddyPort = 8088)
$Here = Split-Path -Parent $MyInvocation.MyCommand.Path
$PidFile = Join-Path $Here 'out\public-pids.txt'
if (Test-Path $PidFile) {
  foreach ($id in (Get-Content $PidFile)) {
    if ($id -match '^\d+$') { & taskkill /PID $id /T /F 2>$null | Out-Null }
  }
  Remove-Item $PidFile -ErrorAction SilentlyContinue
}
# A Caddy left over from an interrupted start (its PID file is gone). Only a process named caddy is stopped:
# another program that happens to use the same port is never touched.
$c = Get-NetTCPConnection -LocalPort $CaddyPort -State Listen -ErrorAction SilentlyContinue
if ($c) {
  foreach ($x in $c) {
    $p = Get-Process -Id $x.OwningProcess -ErrorAction SilentlyContinue
    if ($p -and $p.ProcessName -eq 'caddy') { & taskkill /PID $p.Id /T /F 2>$null | Out-Null }
  }
}
& (Join-Path $Here 'stop-demo.ps1')
Write-Host 'Public address closed.'
