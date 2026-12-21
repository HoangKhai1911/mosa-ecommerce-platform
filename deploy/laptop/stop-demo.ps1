<# Stops the API and web windows started by start-demo.ps1. #>
$Here = Split-Path -Parent $MyInvocation.MyCommand.Path
$PidFile = Join-Path $Here 'out\pids.txt'
if (Test-Path $PidFile) {
  foreach ($id in (Get-Content $PidFile)) {
    if ($id -match '^\d+$') { & taskkill /PID $id /T /F 2>$null | Out-Null }
  }
  Remove-Item $PidFile -ErrorAction SilentlyContinue
}
# Anything still listening on the two ports (for example an old dev server)
foreach ($p in 3000, 3001) {
  $c = Get-NetTCPConnection -LocalPort $p -State Listen -ErrorAction SilentlyContinue
  if ($c) { foreach ($x in $c) { & taskkill /PID $x.OwningProcess /T /F 2>$null | Out-Null } }
}
Write-Host 'Stopped.'
