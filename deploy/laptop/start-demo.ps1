<#
  MOSA demo launcher for one Windows laptop (no Docker). Run it from anywhere in PowerShell.

    .\deploy\laptop\start-demo.ps1 -Build -Setup    first time, and after you apply a patch
    .\deploy\laptop\start-demo.ps1                  every other time
    .\deploy\laptop\start-demo.ps1 -Lan             also reachable from a phone on the same Wi-Fi
    .\deploy\laptop\start-public.ps1               Caddy + Cloudflare Tunnel in front of it (public address; calls this script)
    .\deploy\laptop\stop-demo.ps1                   stop everything

  The API runs in Production mode with the least-privilege SQL login, so Row-Level Security and the
  append-only audit log are enforced exactly as the thesis describes. The browser only talks to port 3000;
  the web server forwards /proxy-api/* to the API on 127.0.0.1:3001.
#>
param(
  [switch]$Build,
  [switch]$Setup,
  [switch]$Lan,
  [switch]$NoBrowser,
  [string]$PublicUrl = ''   # set by start-public.ps1: the https address people outside use (links in e-mails, CORS)
)
$ErrorActionPreference = 'Stop'
$Here = Split-Path -Parent $MyInvocation.MyCommand.Path
$Root = (Resolve-Path (Join-Path $Here '..\..')).Path
$Out  = Join-Path $Here 'out'
$ApiDir = Join-Path $Out 'api'
$WebDir = Join-Path $Out 'web'
$EnvFile = Join-Path $Here 'demo.env'

function Fail($msg) { Write-Host ('ERROR: ' + $msg) -ForegroundColor Red; exit 1 }
function Step($msg) { Write-Host ('== ' + $msg) -ForegroundColor Cyan }
$env:Path = (($env:Path -split ';') | Where-Object { $_ -ne '' } | Select-Object -Unique) -join ';'   # no repeated folders when the script is run many times in one window
# node.exe must be found by the web window. Some PowerShell windows (for example one opened from another tool) start with a short PATH.
if (-not (Get-Command node -ErrorAction SilentlyContinue)) {
  $env:Path = $env:Path + ';' + [Environment]::GetEnvironmentVariable('Path', 'Machine') + ';' + [Environment]::GetEnvironmentVariable('Path', 'User')
}
if (-not (Get-Command node -ErrorAction SilentlyContinue)) {
  foreach ($d in @((Join-Path $env:ProgramFiles 'nodejs'), (Join-Path ${env:ProgramFiles(x86)} 'nodejs'), (Join-Path $env:LOCALAPPDATA 'Programs\nodejs'), $env:NVM_SYMLINK)) {
    if ($d -and (Test-Path (Join-Path $d 'node.exe'))) { $env:Path = $d + ';' + $env:Path; break }
  }
}
if (-not (Get-Command node -ErrorAction SilentlyContinue)) { Fail 'node.exe was not found on this PC path. Open the Start menu entry "Node.js command prompt", type powershell there, and run the script again.' }

# ---------- read demo.env ----------
if (-not (Test-Path $EnvFile)) { Fail "Missing $EnvFile. Copy demo.env.example to demo.env and fill it in." }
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
foreach ($k in 'DB_SERVER', 'DB_NAME', 'APP_DB_USER', 'APP_DB_PASSWORD', 'JWT_SECRET', 'SECRETS_KEY', 'ADMIN_EMAIL', 'ADMIN_PASSWORD') {
  if ((Cfg $k) -eq '') { Fail "demo.env: $k is empty." }
}
if ((Cfg 'JWT_SECRET').Length -lt 32) { Fail 'demo.env: JWT_SECRET must be at least 32 characters.' }

$OwnerCs = 'Server=' + (Cfg 'DB_SERVER') + ';Database=' + (Cfg 'DB_NAME') + ';Trusted_Connection=True;MultipleActiveResultSets=true;TrustServerCertificate=True;'
$AppCs   = 'Server=' + (Cfg 'DB_SERVER') + ';Database=' + (Cfg 'DB_NAME') + ';User Id=' + (Cfg 'APP_DB_USER') + ';Password=' + (Cfg 'APP_DB_PASSWORD') + ';MultipleActiveResultSets=true;TrustServerCertificate=True;'

# ---------- tools ----------
foreach ($tool in 'dotnet', 'node', 'npm') {
  if (-not (Get-Command $tool -ErrorAction SilentlyContinue)) { Fail "'$tool' was not found in PATH." }
}

# ---------- ports ----------
foreach ($p in 3000, 3001) {
  if (Get-NetTCPConnection -LocalPort $p -State Listen -ErrorAction SilentlyContinue) {
    Fail "Port $p is already in use. Close the old dev windows (dotnet run / npm run dev) or run stop-demo.ps1, then try again."
  }
}

# ---------- build ----------
if ($Build -or -not (Test-Path (Join-Path $ApiDir 'Ecom.Api.dll'))) {
  Step 'Building the API (dotnet publish)'
  & dotnet publish (Join-Path $Root 'backend\src\Ecom.Api\Ecom.Api.csproj') -c Release -o $ApiDir --nologo
  if ($LASTEXITCODE -ne 0) { Fail 'dotnet publish failed.' }
}
if ($Build -or -not (Test-Path (Join-Path $WebDir 'server.js'))) {
  Step 'Building the web app (npm run build)'
  Push-Location (Join-Path $Root 'frontend')
  try {
    if (-not (Test-Path 'node_modules')) { & npm ci; if ($LASTEXITCODE -ne 0) { Fail 'npm ci failed.' } }
    $env:NEXT_PUBLIC_API_URL = '/proxy-api'
    $env:DEV_API_PROXY = 'http://127.0.0.1:3001'
    & npm run build
    if ($LASTEXITCODE -ne 0) { Fail 'npm run build failed.' }
  } finally { Pop-Location }
  Step 'Copying the web build'
  & robocopy (Join-Path $Root 'frontend\.next\standalone') $WebDir /MIR /NFL /NDL /NJH /NJS /NP | Out-Null
  if ($LASTEXITCODE -ge 8) { Fail 'Copying the standalone build failed.' }
  & robocopy (Join-Path $Root 'frontend\.next\static') (Join-Path $WebDir '.next\static') /MIR /NFL /NDL /NJH /NJS /NP | Out-Null
  if ($LASTEXITCODE -ge 8) { Fail 'Copying the static files failed.' }
  if (Test-Path (Join-Path $Root 'frontend\public')) {
    & robocopy (Join-Path $Root 'frontend\public') (Join-Path $WebDir 'public') /MIR /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { Fail 'Copying public files failed.' }
  }
}

# ---------- storage (product photos) ----------
$Storage = Cfg 'STORAGE_PATH' (Join-Path $Root 'backend\src\Ecom.Api\storage')
if (-not (Test-Path $Storage)) { New-Item -ItemType Directory -Path $Storage | Out-Null }

# ---------- one-time database setup (owner = Windows login, creates the app login) ----------
if ($Setup) {
  Step 'Database setup (idempotent: schema check, Row-Level Security, app login, reference data)'
  $env:ConnectionStrings__DefaultConnection = $OwnerCs
  $env:ConnectionStrings__App = $AppCs
  $env:Seed__AdminEmail = Cfg 'ADMIN_EMAIL'
  $env:Seed__AdminPassword = Cfg 'ADMIN_PASSWORD'
  & dotnet (Join-Path $ApiDir 'Ecom.Api.dll') setup
  $code = $LASTEXITCODE
  Remove-Item Env:ConnectionStrings__DefaultConnection -ErrorAction SilentlyContinue
  if ($code -ne 0) { Fail 'Database setup failed. If the message mentions login failed, enable "SQL Server and Windows Authentication mode" in SQL Server properties and restart the SQL service.' }
}

# ---------- can the app login sign in? (catch the commonest problem before anything is started) ----------
Step ('Checking SQL login [' + (Cfg 'APP_DB_USER') + '] on database [' + (Cfg 'DB_NAME') + ']')
Add-Type -AssemblyName System.Data -ErrorAction SilentlyContinue
try {
  $probe = New-Object System.Data.SqlClient.SqlConnection $AppCs
  $probe.Open()
  $probe.Close()
} catch {
  $why = $_.Exception.Message
  if ($_.Exception.InnerException) { $why = $_.Exception.InnerException.Message }
  Write-Host ('SQL Server said: ' + $why) -ForegroundColor Yellow
  Write-Host 'Most likely causes:' -ForegroundColor Yellow
  Write-Host ('  1. A login named ' + (Cfg 'APP_DB_USER') + ' already exists with another password (setup only creates a missing login, it never changes one).') -ForegroundColor Yellow
  Write-Host '     Fix: in demo.env set APP_DB_USER to a new name, for example mosa_app, then run again with -Setup.' -ForegroundColor Yellow
  Write-Host '  2. SQL authentication is off: enable "SQL Server and Windows Authentication mode", then restart the SQL Server service.' -ForegroundColor Yellow
  Write-Host '  3. Setup has not been run for this database: run again with -Setup.' -ForegroundColor Yellow
  Fail 'The app login cannot sign in to SQL Server.'
}

# ---------- network addresses ----------
$webUrl = 'http://localhost:3000'
$lanUrls = @()
if ($Lan) {
  $lanUrls = @([System.Net.Dns]::GetHostAddresses([System.Net.Dns]::GetHostName()) |
    Where-Object { $_.AddressFamily -eq 'InterNetwork' -and -not $_.ToString().StartsWith('169.254') -and -not $_.ToString().StartsWith('127.') } |
    ForEach-Object { 'http://' + $_.ToString() + ':3000' })
  if ($lanUrls.Count -gt 0) { $webUrl = $lanUrls[0] }
}
if ($PublicUrl -ne '') {
  if ($PublicUrl -notmatch '^https://[A-Za-z0-9.-]+/?$') { Fail 'PublicUrl must look like https://mosa-shop.id.vn (https, no path).' }
  $localUrl = $webUrl
  $webUrl = $PublicUrl.TrimEnd('/')
  $lanUrls = @()
}

# ---------- start the API ----------
Step 'Starting the API (Production mode, least-privilege login)'
# Never hand the owner connection string to the running API.
Remove-Item Env:ConnectionStrings__DefaultConnection -ErrorAction SilentlyContinue
$env:ASPNETCORE_ENVIRONMENT = 'Production'
$env:ASPNETCORE_URLS = 'http://127.0.0.1:3001'
$env:ConnectionStrings__App = $AppCs
$env:Jwt__Secret = Cfg 'JWT_SECRET'
$env:Security__SecretsKey = Cfg 'SECRETS_KEY'
$env:Cors__Origins__0 = $webUrl
if ($PublicUrl -ne '') { $env:Cors__Origins__1 = $localUrl }   # keep http://localhost:3000 working on this laptop too
$env:App__Url = $webUrl
$env:Business__Url = $webUrl
$env:Payments__PublicApiUrl = 'http://127.0.0.1:3001'
$env:Payments__FrontendUrl = $webUrl
$env:Proxy__TrustForwardedHeaders = 'true'
$env:Storage__Path = $Storage
$env:Ai__Provider = Cfg 'AI_PROVIDER' 'gemini'
$env:Ai__GeminiModel = Cfg 'GEMINI_MODEL' 'gemini-3.5-flash'
$env:Ai__GeminiFallbackModel = Cfg 'GEMINI_FALLBACK_MODEL' 'gemini-3.1-flash-lite'
if ((Cfg 'AI_API_KEY') -ne '') { $env:Ai__ApiKey = Cfg 'AI_API_KEY' }
# Seconds to wait for one AI model before giving up on it (the API default is 12). Gemini 3.x models can need longer.
if ((Cfg 'AI_TIMEOUT_SECONDS') -ne '') { $env:Ai__TimeoutSeconds = Cfg 'AI_TIMEOUT_SECONDS' }
# Some home and venue networks advertise IPv6 but do not route it. .NET then waits for every IPv6 address of the AI provider
# to time out before it tries IPv4, so the assistant never answers. The API only needs IPv4 (it listens on 127.0.0.1).
$env:DOTNET_SYSTEM_NET_DISABLEIPV6 = '1'
if ((Cfg 'MAIL_HOST') -ne '') {
  $env:Mail__Host = Cfg 'MAIL_HOST'
  $env:Mail__Port = Cfg 'MAIL_PORT' '2525'
  $env:Mail__UseSsl = Cfg 'MAIL_SSL' 'false'
  $env:Mail__From = Cfg 'MAIL_FROM' 'shop@mosa.local'
  # Real SMTP (for example Gmail: smtp.gmail.com, 587, SSL true, your address and an App password). Leave both empty for smtp4dev.
  if ((Cfg 'MAIL_USER') -ne '') { $env:Mail__User = Cfg 'MAIL_USER' }
  if ((Cfg 'MAIL_PASSWORD') -ne '') { $env:Mail__Password = Cfg 'MAIL_PASSWORD' }
}
else {
  Write-Host 'Note: MAIL_HOST is empty in demo.env, so no e-mail is sent (registration links, password resets). Set it, or run smtp4dev.' -ForegroundColor Yellow
}
# cmd /k keeps the window open if the API stops, so the error stays readable.
# The API output is also saved to out\api.log so a startup error can be read even after the window is closed.
$apiLog = Join-Path $Out 'api.log'
$apiCmd = "dotnet '" + (Join-Path $ApiDir 'Ecom.Api.dll') + "' 2>&1 | Tee-Object -FilePath '" + $apiLog + "'"
$api = Start-Process -FilePath 'powershell.exe' -ArgumentList '-NoProfile', '-NoExit', '-Command', $apiCmd -WorkingDirectory $ApiDir -PassThru

# ---------- start the web server ----------
Step 'Starting the web server'
$env:NODE_ENV = 'production'
$env:PORT = '3000'
if ($Lan) { $env:HOSTNAME = '0.0.0.0' } else { $env:HOSTNAME = '127.0.0.1' }
# The full path of node.exe is used so that this window does not depend on the PATH that cmd.exe sees.
$nodeExe = (Get-Command node).Source
$web = Start-Process -FilePath 'cmd.exe' -ArgumentList ('/s /k ""' + $nodeExe + '" server.js"') -WorkingDirectory $WebDir -PassThru

if (-not (Test-Path $Out)) { New-Item -ItemType Directory -Path $Out | Out-Null }
Set-Content -Path (Join-Path $Out 'pids.txt') -Value @($api.Id, $web.Id)

# ---------- wait until the whole chain answers ----------
function Wait-Url([string]$url, [int]$seconds) {
  $end = (Get-Date).AddSeconds($seconds)
  while ((Get-Date) -lt $end) {
    try {
      $r = Invoke-WebRequest -Uri $url -UseBasicParsing -TimeoutSec 3
      if ($r.StatusCode -eq 200) { return $true }
    } catch { }
    Start-Sleep -Seconds 1
  }
  return $false
}
Step 'Checking (API -> database, then web -> API)'
if (-not (Wait-Url 'http://127.0.0.1:3001/api/health' 120)) { Fail 'The API did not become healthy. Read the API window (it stays open) for the error and send it to your assistant. Then run stop-demo.ps1.' }
if (-not (Wait-Url 'http://127.0.0.1:3000/proxy-api/health' 60)) { Fail 'The web server could not reach the API. Read the web window (it stays open). If it is fine, rebuild with -Build. Then run stop-demo.ps1.' }

Write-Host ''
Write-Host 'MOSA is running.' -ForegroundColor Green
Write-Host ('  Open: ' + $webUrl)
foreach ($u in $lanUrls) { Write-Host ('  Phone on the same Wi-Fi: ' + $u) }
Write-Host '  Emails: set MAIL_HOST in demo.env (for example smtp4dev, inbox at http://localhost:5000). With MAIL_HOST empty no e-mail is sent.'
Write-Host '  Stop:  .\deploy\laptop\stop-demo.ps1'
if (-not $NoBrowser) { if ($PublicUrl -ne '') { Start-Process $localUrl } else { Start-Process $webUrl } }
