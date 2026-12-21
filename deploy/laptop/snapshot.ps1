<#
  Save or restore a "golden" copy of the demo data: the database and the product photos.

    .\deploy\laptop\snapshot.ps1 -Save        when the data looks the way you want it on stage
    .\deploy\laptop\snapshot.ps1 -Restore     put it back (run stop-demo.ps1 first), then start-demo.ps1
    -Name golden                              default; use another name to keep several versions

  The database backup is written to SQL Server's own backup folder (the SQL service is allowed to write there);
  the photos are zipped into deploy\laptop\snapshots.
#>
param([switch]$Save, [switch]$Restore, [string]$Name = 'golden')
$ErrorActionPreference = 'Stop'
$Here = Split-Path -Parent $MyInvocation.MyCommand.Path
$Root = (Resolve-Path (Join-Path $Here '..\..')).Path
function Fail($msg) { Write-Host ('ERROR: ' + $msg) -ForegroundColor Red; exit 1 }
if (($Save -and $Restore) -or (-not $Save -and -not $Restore)) { Fail 'Use exactly one of -Save or -Restore.' }
if ($Name -notmatch '^[A-Za-z0-9_-]+$') { Fail 'Name may contain only letters, digits, - and _.' }

$cfg = @{}
foreach ($raw in (Get-Content (Join-Path $Here 'demo.env'))) {
  $line = $raw.Trim()
  if ($line -eq '' -or $line.StartsWith('#')) { continue }
  $i = $line.IndexOf('=')
  if ($i -lt 1) { continue }
  $cfg[$line.Substring(0, $i).Trim()] = $line.Substring($i + 1).Trim()
}
$server = $cfg['DB_SERVER']; $db = $cfg['DB_NAME']
if (-not $server -or -not $db) { Fail 'demo.env needs DB_SERVER and DB_NAME.' }
$storage = $cfg['STORAGE_PATH']
if (-not $storage) { $storage = Join-Path $Root 'backend\src\Ecom.Api\storage' }

function Invoke-Sql([string]$sql, [string]$database = 'master') {
  $cs = 'Server=' + $server + ';Database=' + $database + ';Trusted_Connection=True;TrustServerCertificate=True;'
  $conn = New-Object System.Data.SqlClient.SqlConnection $cs
  $conn.Open()
  try {
    $cmd = $conn.CreateCommand()
    $cmd.CommandText = $sql
    $cmd.CommandTimeout = 600
    return $cmd.ExecuteScalar()
  } finally { $conn.Close() }
}

$backupDir = Invoke-Sql "DECLARE @d nvarchar(4000); EXEC master.dbo.xp_instance_regread N'HKEY_LOCAL_MACHINE', N'Software\Microsoft\MSSQLServer\MSSQLServer', N'BackupDirectory', @d OUTPUT; SELECT @d;"
if (-not $backupDir) { Fail 'Could not find the SQL Server backup folder.' }
$bak = Join-Path $backupDir ('mosa_' + $Name + '.bak')
$snapDir = Join-Path $Here 'snapshots'
$zip = Join-Path $snapDir ('mosa_' + $Name + '_photos.zip')
if (-not (Test-Path $snapDir)) { New-Item -ItemType Directory -Path $snapDir | Out-Null }

if ($Save) {
  Write-Host ('Backing up [' + $db + '] to ' + $bak)
  Invoke-Sql ("BACKUP DATABASE [" + $db + "] TO DISK = N'" + $bak + "' WITH INIT, COPY_ONLY, CHECKSUM;") | Out-Null
  if (Test-Path $storage) {
    if (Get-ChildItem $storage -Force -ErrorAction SilentlyContinue) {
      Write-Host ('Zipping photos to ' + $zip)
      Compress-Archive -Path (Join-Path $storage '*') -DestinationPath $zip -Force
    } else { Write-Host 'Photo folder is empty; nothing to zip.' }
  }
  Write-Host ('Saved snapshot "' + $Name + '".') -ForegroundColor Green
} else {
  if (Get-NetTCPConnection -LocalPort 3001 -State Listen -ErrorAction SilentlyContinue) { Fail 'The API is running. Run stop-demo.ps1 first.' }
  if (-not (Test-Path $bak)) { Fail ('Snapshot not found: ' + $bak) }
  Write-Host ('Restoring [' + $db + '] from ' + $bak)
  Invoke-Sql ("ALTER DATABASE [" + $db + "] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;") | Out-Null
  try {
    Invoke-Sql ("RESTORE DATABASE [" + $db + "] FROM DISK = N'" + $bak + "' WITH REPLACE, RECOVERY;") | Out-Null
  } finally {
    Invoke-Sql ("ALTER DATABASE [" + $db + "] SET MULTI_USER;") | Out-Null
  }
  if (Test-Path $zip) {
    Write-Host 'Restoring photos'
    if (Test-Path $storage) { Get-ChildItem $storage -Force | Remove-Item -Recurse -Force } else { New-Item -ItemType Directory -Path $storage | Out-Null }
    Expand-Archive -Path $zip -DestinationPath $storage -Force
  }
  Write-Host ('Restored snapshot "' + $Name + '". Now run start-demo.ps1.') -ForegroundColor Green
}
