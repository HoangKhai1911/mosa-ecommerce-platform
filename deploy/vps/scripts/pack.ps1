<#
  Packs the project into mosa-deploy.zip (no node_modules, build output, photos, passwords or backups) to upload to the server.
  Run it from the project folder:
    powershell -ExecutionPolicy Bypass -File deploy\vps\scripts\pack.ps1
  Then upload:   scp mosa-deploy.zip root@SERVER_IP:/opt/mosa/
#>
$ErrorActionPreference = 'Stop'
$Root = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..')).Path
$Tmp = Join-Path $env:TEMP 'mosa-pack'
if (Test-Path $Tmp) { Remove-Item $Tmp -Recurse -Force }
New-Item -ItemType Directory -Path $Tmp | Out-Null

# robocopy exit codes 0-7 mean "copied, no failure". Excluded by name: build output and tools. Excluded by full path (the names also
# appear in real source folders): snapshots, seed output, photo folders.
$skipDirs = @('node_modules', '.next', 'bin', 'obj', '.git', '.vs', 'mosa-pack',
  (Join-Path $Root 'deploy\laptop\snapshots'), (Join-Path $Root 'tools\seed\out'),
  (Join-Path $Root 'deploy\vps\backups'), (Join-Path $Root 'backend\storage'))
robocopy $Root $Tmp /E /XD $skipDirs /XF demo.env .env .env.local *.bak *.zip *.user /NFL /NDL /NJH /NJS /NP | Out-Null
if ($LASTEXITCODE -ge 8) { throw "robocopy failed with code $LASTEXITCODE" }

# Product photos are saved next to the code in backend\src\Ecom.Api\Storage (the folder also holds FileStore.cs): keep only the .cs files.
$photoDir = Join-Path $Tmp 'backend\src\Ecom.Api\Storage'
if (Test-Path $photoDir) {
  Get-ChildItem $photoDir -Recurse -File | Where-Object { $_.Extension -ne '.cs' } | Remove-Item -Force
  Get-ChildItem $photoDir -Recurse -Directory | Sort-Object { $_.FullName.Length } -Descending | Where-Object { -not (Get-ChildItem $_.FullName -Force) } | Remove-Item -Force
}

$Zip = Join-Path $Root 'mosa-deploy.zip'
if (Test-Path $Zip) { Remove-Item $Zip -Force }
# .NET ZipFile writes forward slashes, so the archive unpacks cleanly on Linux (Compress-Archive in old PowerShell does not)
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($Tmp, $Zip)
Remove-Item $Tmp -Recurse -Force
Write-Host ('Created ' + $Zip + ' (' + [math]::Round((Get-Item $Zip).Length / 1MB, 1) + ' MB)') -ForegroundColor Green
Write-Host 'Next: scp mosa-deploy.zip root@SERVER_IP:/opt/mosa/'
