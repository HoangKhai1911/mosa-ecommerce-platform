<#
  Opens the laptop demo to the internet the way the production stack does it:
  Caddy (reverse proxy) in front of the web server, and a Cloudflare Tunnel in front of Caddy.

    .\deploy\laptop\start-public.ps1            quick tunnel: a random https://xxxx.trycloudflare.com address, no account needed
    .\deploy\laptop\start-public.ps1 -Build     the same, and rebuild the app first (after you apply a patch)
    .\deploy\laptop\start-public.ps1 -CaddyPort 8090   use another local port for Caddy (default 8088) if another program has it
    .\deploy\laptop\stop-public.ps1             stop everything

  With CF_TUNNEL_TOKEN and PUBLIC_URL set in demo.env it uses your own domain instead
  (see docs\HUONG-DAN-CHAY-CONG-KHAI.md). It calls start-demo.ps1, so demo.env must be filled in already.

  Internet  ->  Cloudflare (HTTPS)  ->  cloudflared  ->  Caddy 127.0.0.1:8088  ->  web 3000  ->  /proxy-api  ->  API 3001
#>
param(
  [switch]$Build,
  [switch]$Setup,
  [int]$CaddyPort = 8088
)
$ErrorActionPreference = 'Stop'
$env:MOSA_CADDY_PORT = [string]$CaddyPort   # read by Caddyfile.laptop
$Here = Split-Path -Parent $MyInvocation.MyCommand.Path
$Out = Join-Path $Here 'out'
$EnvFile = Join-Path $Here 'demo.env'
$Caddyfile = Join-Path $Here 'Caddyfile.laptop'
$PidFile = Join-Path $Out 'public-pids.txt'
$CfLog = Join-Path $Out 'cloudflared.log'
$CfOut = Join-Path $Out 'cloudflared.out.log'

function Fail($msg) { Write-Host ('ERROR: ' + $msg) -ForegroundColor Red; exit 1 }
function Step($msg) { Write-Host ('== ' + $msg) -ForegroundColor Cyan }
function Wait-Url([string]$url, [int]$seconds) {
  $end = (Get-Date).AddSeconds($seconds)
  while ((Get-Date) -lt $end) {
    try {
      $r = Invoke-WebRequest -Uri $url -UseBasicParsing -TimeoutSec 5
      if ($r.StatusCode -eq 200) { return $true }
    } catch { }
    Start-Sleep -Seconds 1
  }
  return $false
}

# ---------- demo.env (only the two public-address keys are read here) ----------
if (-not (Test-Path $EnvFile)) { Fail "Missing $EnvFile. Copy demo.env.example to demo.env and fill it in (see DEPLOY-LAPTOP.md)." }
$cfg = @{}
foreach ($raw in (Get-Content $EnvFile)) {
  $line = $raw.Trim()
  if ($line -eq '' -or $line.StartsWith('#')) { continue }
  $i = $line.IndexOf('=')
  if ($i -lt 1) { continue }
  $cfg[$line.Substring(0, $i).Trim()] = $line.Substring($i + 1).Trim()
}
function Cfg([string]$name) { if ($cfg.ContainsKey($name)) { return $cfg[$name] } else { return '' } }
$token = Cfg 'CF_TUNNEL_TOKEN'
$ownUrl = (Cfg 'PUBLIC_URL').TrimEnd('/')

# ---------- tools ----------
# A PowerShell window opened before winget installed the tools does not know their folders yet. Rebuild PATH from the
# registry, then also look in winget's own folders and in deploy\laptop\bin (for a file downloaded by hand).
$env:Path = [Environment]::GetEnvironmentVariable('Path', 'Machine') + ';' + [Environment]::GetEnvironmentVariable('Path', 'User') + ';' + $env:Path
$wingetRoot = Join-Path $env:LOCALAPPDATA 'Microsoft\WinGet'
foreach ($d in @((Join-Path $wingetRoot 'Links'), (Join-Path $Here 'bin'))) {
  if (Test-Path $d) { $env:Path = $d + ';' + $env:Path }
}
$pkgRoot = Join-Path $wingetRoot 'Packages'
if (Test-Path $pkgRoot) {
  foreach ($pkg in @('CaddyServer.Caddy*', 'Cloudflare.cloudflared*')) {
    $hit = Get-ChildItem $pkgRoot -Directory -Filter $pkg -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($hit) { $env:Path = $hit.FullName + ';' + $env:Path }
  }
}
# Running this script again and again in one window must not make PATH longer every time: remove repeated folders.
$env:Path = (($env:Path -split ';') | Where-Object { $_ -ne '' } | Select-Object -Unique) -join ';'
$needs = @(@('caddy', 'CaddyServer.Caddy'), @('cloudflared', 'Cloudflare.cloudflared'))
foreach ($t in $needs) {
  if (-not (Get-Command $t[0] -ErrorAction SilentlyContinue)) {
    Fail ("'" + $t[0] + "' was not found. Install it with:  winget install --id " + $t[1] + " -e   (or put " + $t[0] + ".exe in deploy\laptop\bin), then run this script again.")
  }
}
Write-Host ('caddy: ' + (Get-Command caddy).Source)
Write-Host ('cloudflared: ' + (Get-Command cloudflared).Source)
if (Get-NetTCPConnection -LocalPort $CaddyPort -State Listen -ErrorAction SilentlyContinue) {
  Fail ('Port ' + $CaddyPort + ' is already in use. If it is a Caddy left from an earlier start, run .\deploy\laptop\stop-public.ps1. If another program owns it, pick another port, for example: .\deploy\laptop\start-public.ps1 -CaddyPort 8090')
}
if (Test-Path $PidFile) { Fail 'start-public.ps1 seems to be running already. Run .\deploy\laptop\stop-public.ps1 first.' }
if (-not (Test-Path $Out)) { New-Item -ItemType Directory -Path $Out | Out-Null }
Remove-Item $CfLog, $CfOut -ErrorAction SilentlyContinue

# ---------- Caddy ----------
Step ('Starting Caddy (reverse proxy on 127.0.0.1:' + $CaddyPort + ')')
# cmd /k keeps the window open if Caddy stops, so the error stays readable.
# The full path of caddy.exe is used so that this window does not depend on the PATH that cmd.exe sees.
$caddyExe = (Get-Command caddy).Source
$caddy = Start-Process -FilePath 'cmd.exe' -ArgumentList ('/s /k ""' + $caddyExe + '" run --config "' + $Caddyfile + '" --adapter caddyfile"') -PassThru -WindowStyle Minimized
Set-Content -Path $PidFile -Value @($caddy.Id)

# ---------- Cloudflare Tunnel ----------
if ($token -ne '') {
  if ($ownUrl -notmatch '^https://[A-Za-z0-9.-]+$') { Fail 'demo.env: PUBLIC_URL must look like https://mosa-shop.id.vn (https, no path) when CF_TUNNEL_TOKEN is set.' }
  Step ('Starting the Cloudflare Tunnel for ' + $ownUrl)
  Write-Host ('  (In Cloudflare, the tunnel Public Hostname must point to HTTP localhost:' + $CaddyPort + ')')
  $cf = Start-Process -FilePath 'cmd.exe' -ArgumentList '/k', ('cloudflared tunnel --no-autoupdate run --token ' + $token) -PassThru -WindowStyle Minimized
  Add-Content -Path $PidFile -Value $cf.Id
  $publicUrl = $ownUrl
} else {
  Step 'Starting a quick Cloudflare Tunnel (random address, no account)'
  $cf = Start-Process -FilePath 'cloudflared' -ArgumentList 'tunnel', '--no-autoupdate', '--url', ('http://127.0.0.1:' + $CaddyPort) -RedirectStandardError $CfLog -RedirectStandardOutput $CfOut -PassThru -WindowStyle Hidden
  Add-Content -Path $PidFile -Value $cf.Id
  $publicUrl = ''
  $end = (Get-Date).AddSeconds(60)
  while ((Get-Date) -lt $end -and $publicUrl -eq '' -and -not $cf.HasExited) {
    Start-Sleep -Seconds 1
    $txt = ''
    try { $txt = Get-Content $CfLog -Raw -ErrorAction Stop } catch { }
    if ($txt -and $txt -match 'https://[a-z0-9-]+\.trycloudflare\.com') { $publicUrl = $Matches[0] }
  }
  if ($publicUrl -eq '') {
    Fail 'cloudflared did not print an address. Read deploy\laptop\out\cloudflared.log. If the folder %USERPROFILE%\.cloudflared contains config.yml, rename it and try again (quick tunnels do not work with it). Then run stop-public.ps1.'
  }
}

# ---------- MOSA itself ----------
Step ('Starting MOSA (API + web) for ' + $publicUrl)
$demoArgs = @{ PublicUrl = $publicUrl; NoBrowser = $true }
if ($Build) { $demoArgs.Build = $true }
if ($Setup) { $demoArgs.Setup = $true }
$global:LASTEXITCODE = 0
& (Join-Path $Here 'start-demo.ps1') @demoArgs
if ($LASTEXITCODE -gt 0) { Fail 'start-demo.ps1 failed (read the messages above). Run stop-public.ps1 before you try again.' }

# ---------- check the whole chain ----------
Step 'Checking Caddy -> web -> API, then the public address'
if (-not (Wait-Url ('http://127.0.0.1:' + $CaddyPort + '/proxy-api/health') 60)) { Fail 'Caddy could not reach the web server. Look at the Caddy window (minimized on the taskbar). Then run stop-public.ps1.' }
$publicOk = Wait-Url ($publicUrl + '/proxy-api/health') 90

Write-Host ''
Write-Host 'MOSA is public.' -ForegroundColor Green
Write-Host ('  Address: ' + $publicUrl)
if (-not $publicOk) { Write-Host '  (The address did not answer yet. A new address can take a minute to appear; wait and open it again.)' -ForegroundColor Yellow }
Write-Host '  Try it from a phone on 4G (Wi-Fi off) to be sure it is reachable from outside.'
Write-Host '  Only demo data should be in this database while it is public. Stop with: .\deploy\laptop\stop-public.ps1'
Start-Process 'http://localhost:3000'
