<#
  Copy the e-mail and AI settings you used when you ran the API locally (dotnet run) into demo.env.

  Why: the demo launcher runs the API in Production mode, and Production does not read user-secrets, so the Gmail
  account and the AI key you set in the terminal never reached it. Nothing secret is printed by this script.

    .\deploy\laptop\sync-local-config.ps1             copy the settings into demo.env
    .\deploy\laptop\sync-local-config.ps1 -DryRun     only show what would change
    .\deploy\laptop\sync-local-config.ps1 -SkipAi     (or -SkipMail) leave that group alone

  Where it looks: the user-secrets of backend\src\Ecom.Api, then the Windows user and machine environment variables
  Mail__* and Ai__* (the same order ASP.NET Core uses: an environment variable wins over a user-secret).
  A copy of the old demo.env is saved in your TEMP folder first.
#>
param([switch]$DryRun, [switch]$SkipMail, [switch]$SkipAi)
$ErrorActionPreference = 'Stop'
$Here = Split-Path -Parent $MyInvocation.MyCommand.Path
$Root = (Resolve-Path (Join-Path $Here '..\..')).Path
$EnvFile = Join-Path $Here 'demo.env'
$Project = Join-Path $Root 'backend\src\Ecom.Api\Ecom.Api.csproj'
if (-not (Test-Path $EnvFile)) { throw "Missing $EnvFile" }
if (-not (Test-Path $Project)) { throw "Missing $Project" }

$found = @{}

# 1) user-secrets (what Development mode reads)
if (Get-Command dotnet -ErrorAction SilentlyContinue) {
  $old = $ErrorActionPreference
  $ErrorActionPreference = 'Continue'
  try { $text = & dotnet user-secrets list --project $Project 2>&1 | ForEach-Object { "$_" } } catch { $text = @() }
  $ErrorActionPreference = $old
  foreach ($s in $text) {
    $i = $s.IndexOf(' = ')
    if ($i -gt 0) { $found[$s.Substring(0, $i).Trim()] = $s.Substring($i + 3).TrimEnd("`r", "`n") }
  }
}
$fromSecrets = $found.Count

# 2) Windows environment variables saved with setx or System Properties (Machine first, then User, so User wins).
#    The current PowerShell session is skipped on purpose: start-demo.ps1 sets Mail__* and Ai__* there, and they would be read back.
foreach ($scope in 'Machine', 'User') {
  $vars = [Environment]::GetEnvironmentVariables($scope)
  foreach ($name in $vars.Keys) {
    if ($name -like 'Mail__*' -or $name -like 'Ai__*') { $found[($name -replace '__', ':')] = [string]$vars[$name] }
  }
}
Write-Host ("Found {0} setting(s) in user-secrets and {1} more in Windows environment variables." -f $fromSecrets, ($found.Count - $fromSecrets)) -ForegroundColor Cyan

function Pick([string]$k, [string]$d) {
  if ($found.ContainsKey($k) -and $found[$k] -ne '') { return $found[$k] }
  return $d
}

$plan = [ordered]@{}
if (-not $SkipMail) {
  if ((Pick 'Mail:Host' '') -ne '') {
    $plan['MAIL_HOST'] = Pick 'Mail:Host' ''
    $plan['MAIL_PORT'] = Pick 'Mail:Port' '587'
    $plan['MAIL_SSL'] = Pick 'Mail:UseSsl' 'true'
    $plan['MAIL_USER'] = Pick 'Mail:User' ''
    $plan['MAIL_PASSWORD'] = Pick 'Mail:Password' ''
    $from = Pick 'Mail:From' ''
    if ($from -eq '') { $from = $plan['MAIL_USER'] }
    if ($from -ne '') { $plan['MAIL_FROM'] = $from }
  }
  else { Write-Host 'No Mail:Host found, so the e-mail settings in demo.env are left as they are.' -ForegroundColor Yellow }
}
if (-not $SkipAi) {
  $any = $false
  foreach ($pair in @(@('Ai:Provider', 'AI_PROVIDER'), @('Ai:ApiKey', 'AI_API_KEY'), @('Ai:GeminiModel', 'GEMINI_MODEL'), @('Ai:GeminiFallbackModel', 'GEMINI_FALLBACK_MODEL'), @('Ai:TimeoutSeconds', 'AI_TIMEOUT_SECONDS'))) {
    $v = Pick $pair[0] ''
    if ($v -ne '') { $plan[$pair[1]] = $v; $any = $true }
  }
  if (-not $any) { Write-Host 'No Ai:* settings found, so the AI settings in demo.env are left as they are.' -ForegroundColor Yellow }
}

if ($plan.Count -eq 0) {
  Write-Host 'Nothing to copy. If you set them with another method, put the values into demo.env by hand.' -ForegroundColor Yellow
  exit 0
}

$secret = 'MAIL_PASSWORD', 'AI_API_KEY'
Write-Host ''
Write-Host 'demo.env will get:' -ForegroundColor Cyan
foreach ($k in $plan.Keys) {
  $v = [string]$plan[$k]
  if ($v -eq '') { $shown = '(empty)' }
  elseif ($secret -contains $k) { $shown = '(' + $v.Length + ' characters, hidden)' }
  else { $shown = $v }
  Write-Host ('  {0,-22} {1}' -f $k, $shown)
}
if ($DryRun) { Write-Host ''; Write-Host 'Dry run: demo.env was not changed.'; exit 0 }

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
Write-Host 'demo.env updated.' -ForegroundColor Green
Write-Host ('Old copy: ' + $backup + '  (contains secrets, delete it when you are happy)')
Write-Host 'Next: .\deploy\laptop\stop-demo.ps1  then  .\deploy\laptop\start-demo.ps1'
