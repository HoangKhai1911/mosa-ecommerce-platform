<#
  Calls Gemini directly with the key and model names in demo.env, and prints for each model the HTTP status, the time taken
  and Google's own error text. The key is never printed. Use it to find out why the shop assistant says "Assistant unavailable".

    .\deploy\laptop\test-ai.ps1             test the models in demo.env (two calls each)
    .\deploy\laptop\test-ai.ps1 -Apply      also write the fastest working model order and a 20 s timeout into demo.env

  If AI_API_KEY is empty in demo.env, the Windows user variable Ai__ApiKey is used (the launcher does the same).
#>
param([switch]$Apply)
$ErrorActionPreference = 'Stop'
$Here = Split-Path -Parent $MyInvocation.MyCommand.Path
$EnvFile = Join-Path $Here 'demo.env'
if (-not (Test-Path $EnvFile)) { throw "Missing $EnvFile" }

$cfg = @{}
foreach ($raw in (Get-Content $EnvFile)) {
  $line = $raw.Trim()
  if ($line -eq '' -or $line.StartsWith('#')) { continue }
  $i = $line.IndexOf('=')
  if ($i -lt 1) { continue }
  $cfg[$line.Substring(0, $i).Trim()] = $line.Substring($i + 1).Trim()
}
function Cfg([string]$name, [string]$default = '') {
  if ($cfg.ContainsKey($name) -and $cfg[$name] -ne '') { return $cfg[$name] }
  return $default
}

$key = Cfg 'AI_API_KEY'
$keySource = 'demo.env'
if ($key -eq '') { $key = [Environment]::GetEnvironmentVariable('Ai__ApiKey', 'User'); $keySource = 'Windows variable Ai__ApiKey' }
if ([string]::IsNullOrWhiteSpace($key)) { throw 'No AI key: AI_API_KEY is empty in demo.env and Ai__ApiKey is not set.' }
$key = $key.Trim().Trim([char[]]@([char]34, [char]39, [char]32))
Write-Host ('Key from {0}: {1} characters, starts with "{2}"' -f $keySource, $key.Length, $key.Substring(0, [Math]::Min(2, $key.Length)))
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

function Test-Model([string]$model) {
  $url = 'https://generativelanguage.googleapis.com/v1beta/models/' + [uri]::EscapeDataString($model) + ':generateContent'
  $body = '{"contents":[{"role":"user","parts":[{"text":"In about 80 words, suggest how to style a white oxford shirt for the office."}]}],"generationConfig":{"maxOutputTokens":2048}}'
  $status = 0
  $detail = ''
  $sw = [Diagnostics.Stopwatch]::StartNew()
  try {
    $r = Invoke-WebRequest -Uri $url -Method Post -Body $body -ContentType 'application/json' -Headers @{ 'x-goog-api-key' = $key } -UseBasicParsing -TimeoutSec 60
    $status = [int]$r.StatusCode
  }
  catch {
    $err = $_
    $resp = $err.Exception.Response
    if ($resp) { $status = [int]$resp.StatusCode }
    $raw = ''
    if ($err.ErrorDetails -and $err.ErrorDetails.Message) { $raw = $err.ErrorDetails.Message }
    elseif ($resp) { try { $raw = (New-Object IO.StreamReader($resp.GetResponseStream())).ReadToEnd() } catch { $raw = '' } }
    $detail = $err.Exception.Message
    if ($raw -ne '') {
      try { $j = $raw | ConvertFrom-Json; if ($j.error) { $detail = [string]$j.error.status + ': ' + [string]$j.error.message } } catch { $detail = $raw }
    }
  }
  $sw.Stop()
  $detail = $detail.Replace($key, '***')
  if ($detail.Length -gt 220) { $detail = $detail.Substring(0, 220) + '...' }
  return [pscustomobject]@{ Model = $model; Status = $status; Seconds = [Math]::Round($sw.Elapsed.TotalSeconds, 1); Detail = $detail }
}

$models = @((Cfg 'GEMINI_MODEL' 'gemini-3.5-flash'), (Cfg 'GEMINI_FALLBACK_MODEL' 'gemini-3.1-flash-lite')) | Where-Object { $_ -ne '' } | Select-Object -Unique
$all = @()
foreach ($m in $models) {
  foreach ($n in 1, 2) {
    $r = Test-Model $m
    $all += $r
    $color = 'Green'
    if ($r.Status -ne 200) { $color = 'Red' }
    Write-Host ('{0,-26} try {1}: HTTP {2,-3}  {3,5} s  {4}' -f $m, $n, $r.Status, $r.Seconds, $r.Detail) -ForegroundColor $color
  }
}

Write-Host ''
$bad = $all | Where-Object { $_.Status -ne 200 }
$okModels = @()
foreach ($m in $models) {
  $good = @($all | Where-Object { $_.Model -eq $m -and $_.Status -eq 200 })
  if ($good.Count -gt 0) { $okModels += [pscustomobject]@{ Model = $m; Avg = ($good | Measure-Object -Property Seconds -Average).Average } }
}
if (@($bad).Count -eq 0) { Write-Host 'Both models answered.' -ForegroundColor Green }
foreach ($b in $bad) {
  switch ($b.Status) {
    429 { Write-Host ('{0}: quota or rate limit (free keys have per-minute and per-day limits). Wait, use another key, or use the other model first.' -f $b.Model); break }
    400 { Write-Host ('{0}: HTTP 400. If the text says the API key is not valid, the key in demo.env is wrong or is not a Gemini API key.' -f $b.Model); break }
    401 { Write-Host ('{0}: the key was rejected.' -f $b.Model); break }
    403 { Write-Host ('{0}: the key was rejected or the Gemini API is not enabled for it.' -f $b.Model); break }
    404 { Write-Host ('{0}: no such model name. Check GEMINI_MODEL / GEMINI_FALLBACK_MODEL.' -f $b.Model); break }
    503 { Write-Host ('{0}: Google says the model is busy. Try again in a minute.' -f $b.Model); break }
    0 { Write-Host ('{0}: no answer (network, firewall, VPN, or slower than 60 s).' -f $b.Model); break }
    default { Write-Host ('{0}: HTTP {1}.' -f $b.Model, $b.Status) }
  }
}
foreach ($o in $okModels) {
  if ($o.Avg -gt 10) { Write-Host ('{0} works but takes {1} s on average. The API gives up after 12 s unless AI_TIMEOUT_SECONDS is set.' -f $o.Model, [Math]::Round($o.Avg, 1)) -ForegroundColor Yellow }
}

if ($Apply) {
  if (@($okModels).Count -eq 0) { Write-Host 'Nothing works yet, so demo.env was not changed.' -ForegroundColor Yellow; exit 1 }
  $sorted = @($okModels | Sort-Object -Property Avg)
  $plan = [ordered]@{ 'GEMINI_MODEL' = $sorted[0].Model; 'AI_TIMEOUT_SECONDS' = '20' }
  if ($sorted.Count -gt 1) { $plan['GEMINI_FALLBACK_MODEL'] = $sorted[1].Model }
  $backup = Join-Path $env:TEMP ('demo.env.' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '.bak')
  Copy-Item $EnvFile $backup -Force
  $lines = [System.IO.File]::ReadAllLines($EnvFile)
  foreach ($k in $plan.Keys) {
    $pattern = '^\s*' + [regex]::Escape($k) + '\s*='
    $out = New-Object System.Collections.Generic.List[string]
    $done = $false
    foreach ($l in $lines) {
      if ((-not $done) -and ($l -match $pattern)) { $out.Add($k + '=' + $plan[$k]); $done = $true }
      else { $out.Add($l) }
    }
    if (-not $done) { $out.Add($k + '=' + $plan[$k]) }
    $lines = $out.ToArray()
  }
  [System.IO.File]::WriteAllLines($EnvFile, $lines, (New-Object System.Text.UTF8Encoding($false)))
  Write-Host ''
  Write-Host 'demo.env updated:' -ForegroundColor Green
  foreach ($k in $plan.Keys) { Write-Host ('  {0}={1}' -f $k, $plan[$k]) }
  Write-Host 'Next: .\deploy\laptop\stop-demo.ps1  then  .\deploy\laptop\start-demo.ps1'
}
