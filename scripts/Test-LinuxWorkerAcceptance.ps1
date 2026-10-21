param([string]$Distribution = 'Ubuntu-24.04', [switch]$ConnectProbeOnly)

$ErrorActionPreference = 'Stop'
$taskRepo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$taskRun = [guid]::NewGuid().ToString('N')
$taskRoot = Join-Path $taskRepo "artifacts/verification/task87/worker-native/$taskRun"
$taskData = Join-Path $taskRoot 'pg-data'
$taskRole = 'linux87_' + $taskRun.Substring(0, 12)
$taskBin = 'C:/Program Files/PostgreSQL/18/bin'
$taskPsql = Join-Path $taskBin 'psql.exe'
$taskCtl = Join-Path $taskBin 'pg_ctl.exe'
$taskStarted = $false
$taskFailure = $null
$taskCleanup = [ordered]@{ RunId=$taskRun; UserDatabaseTouched=$false; ProvidersEnabled=$false; PgStopped=$false }
$taskSecret = [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
$taskManifest = Get-Content -Raw -LiteralPath (Join-Path $taskRepo 'artifacts/verification/task87/servicing13/linux-release13-manifest.json') | ConvertFrom-Json
$taskWorker = $taskManifest.Outputs.worker
foreach ($taskFile in $taskWorker.Files) {
    $taskPath = Join-Path (Join-Path $taskRepo $taskWorker.Root) $taskFile.Path
    if (!(Test-Path -LiteralPath $taskPath) -or (Get-FileHash -Algorithm SHA256 -LiteralPath $taskPath).Hash -ne $taskFile.Sha256) { throw 'The selected Linux worker release differs from its manifest.' }
}
if (!(Test-Path -LiteralPath $taskPsql)) { throw 'Existing PostgreSQL18 tools are required; this script does not install software.' }
$taskLinuxRepo = & wsl.exe -d $Distribution --exec wslpath -a -u $taskRepo
if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace([string]$taskLinuxRepo)) { throw 'Cannot resolve the selected repository in WSL.' }
$taskLinuxHelper = ([string]$taskLinuxRepo).TrimEnd('/') + '/scripts/verification/linux_worker_acceptance.py'
$taskNetworkJson = & wsl.exe -d $Distribution --exec python3 -c "import json,pathlib,socket; s=socket.socket(socket.AF_INET,socket.SOCK_DGRAM); s.connect(('192.0.2.1',9)); ip=s.getsockname()[0]; s.close(); rows=[r.split() for r in pathlib.Path('/proc/net/route').read_text().splitlines()[1:]]; print(json.dumps({'guest':ip,'gateway':next(socket.inet_ntoa(bytes.fromhex(r[2])[::-1]) for r in rows if r[1]=='00000000')}))"
if ($LASTEXITCODE -ne 0) { throw 'Cannot inspect the chosen WSL network.' }
$taskNetwork = $taskNetworkJson | ConvertFrom-Json
$taskAdapter = @(Get-NetIPAddress -AddressFamily IPv4 -IPAddress $taskNetwork.gateway | Where-Object InterfaceAlias -Like '*WSL*')
if ($taskAdapter.Count -ne 1 -or $taskNetwork.guest -notmatch '^172\.' -or $taskNetwork.gateway -notmatch '^172\.') { throw 'The gateway must be an existing WSL virtual adapter; no LAN binding is allowed.' }
$taskListener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
$taskListener.Start()
$taskPort = $taskListener.LocalEndpoint.Port
$taskListener.Stop()
if ($taskPort -lt 49152 -or $taskPort -in @(1234,5167,55879,55989)) { throw 'The fixture requires a separate ephemeral high port.' }
New-Item -ItemType Directory -Path $taskRoot | Out-Null
$taskOwner = [Security.Principal.WindowsIdentity]::GetCurrent().Name
& icacls.exe $taskRoot /inheritance:r /grant:r ($taskOwner + ':(OI)(CI)F') *> (Join-Path $taskRoot 'directory-acl.log')
if ($LASTEXITCODE -ne 0) { throw 'Cannot restrict the owned fixture directory.' }
Set-Content -LiteralPath (Join-Path $taskRoot '.linux87-owner') -Value $taskRun -NoNewline
$taskPasswordFile = Join-Path $taskRoot 'init-password.tmp'
try {
    Set-Content -LiteralPath $taskPasswordFile -Value $taskSecret -Encoding utf8NoBOM
    & (Join-Path $taskBin 'initdb.exe') -D $taskData -U $taskRole --encoding=UTF8 --no-locale --auth-host=scram-sha-256 --auth-local=trust --pwfile=$taskPasswordFile *> (Join-Path $taskRoot 'pg-init.log')
    if ($LASTEXITCODE -ne 0) { throw 'Owned PostgreSQL initialization failed; inspect pg-init.log.' }
    Remove-Item -LiteralPath $taskPasswordFile
    @"
listen_addresses = '127.0.0.1,$($taskNetwork.gateway)'
port = $taskPort
max_connections = 24
shared_buffers = '16MB'
log_statement = 'none'
log_connections = on
log_disconnections = off
"@ | Add-Content -LiteralPath (Join-Path $taskData 'postgresql.conf') -Encoding utf8NoBOM
    @"
host all $taskRole 127.0.0.1/32 trust
host all $taskRole $($taskNetwork.guest)/32 scram-sha-256
host all all 0.0.0.0/0 reject
host all all ::0/0 reject
"@ | Set-Content -LiteralPath (Join-Path $taskData 'pg_hba.conf') -Encoding utf8NoBOM
    $taskStarter = Start-Process -FilePath $taskCtl -ArgumentList @('-D',('"'+$taskData+'"'),'-l',('"'+(Join-Path $taskRoot 'pg-server.log')+'"'),'-w','start') -WindowStyle Hidden -PassThru -RedirectStandardOutput (Join-Path $taskRoot 'pg-start.stdout.log') -RedirectStandardError (Join-Path $taskRoot 'pg-start.stderr.log')
    if (!$taskStarter.WaitForExit(15000) -or $taskStarter.ExitCode -ne 0) { throw 'Owned PostgreSQL starter did not exit successfully; inspect pg-start logs.' }
    $taskStarted = $true
    $taskIdentity = & $taskPsql -X -w -h 127.0.0.1 -p $taskPort -U $taskRole -d postgres -Atc "SELECT current_setting('data_directory')"
    if ($LASTEXITCODE -ne 0 -or [IO.Path]::GetFullPath([string]$taskIdentity) -ne [IO.Path]::GetFullPath($taskData)) { throw 'Owned PostgreSQL identity mismatch.' }
    & $taskPsql -X -w -h 127.0.0.1 -p $taskPort -U $taskRole -d postgres -v ON_ERROR_STOP=1 -c "CREATE DATABASE $taskRole OWNER $taskRole" *> (Join-Path $taskRoot 'pg-create.log')
    if ($LASTEXITCODE -ne 0) { throw 'Cannot create the owned fixture database.' }
    & $taskPsql -X -w -h 127.0.0.1 -p $taskPort -U $taskRole -d $taskRole -v ON_ERROR_STOP=1 -f (Join-Path $taskRepo 'src/Roblox.Trends.Infrastructure.Persistence/Migrations/deploy.sql') *> (Join-Path $taskRoot 'pg-migrate.log')
    if ($LASTEXITCODE -ne 0) { throw 'Owned schema23 migration failed.' }
    $taskContext = [ordered]@{ runId=$taskRun; root=$taskRoot; data=$taskData; pgBin=$taskBin; port=$taskPort; role=$taskRole; database=$taskRole; guest=$taskNetwork.guest; gateway=$taskNetwork.gateway; password=$taskSecret; connectProbeOnly=[bool]$ConnectProbeOnly }
    $taskPublic = [ordered]@{}
    foreach ($taskKey in $taskContext.Keys) { if ($taskKey -ne 'password') { $taskPublic[$taskKey]=$taskContext[$taskKey] } }
    $taskPublic | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $taskRoot 'fixture-identity.json') -Encoding utf8NoBOM
    $taskStart = [Diagnostics.ProcessStartInfo]::new('wsl.exe')
    foreach ($taskArg in @('-d',$Distribution,'--exec','python3',$taskLinuxHelper)) { $taskStart.ArgumentList.Add($taskArg) }
    $taskStart.UseShellExecute=$false
    $taskStart.CreateNoWindow=$true
    $taskStart.RedirectStandardInput=$true
    $taskStart.RedirectStandardOutput=$true
    $taskStart.RedirectStandardError=$true
    $taskProcess = [Diagnostics.Process]::Start($taskStart)
    $taskErrors = $taskProcess.StandardError.ReadToEndAsync()
    $taskProcess.StandardInput.WriteLine(($taskContext | ConvertTo-Json -Compress))
    $taskProcess.StandardInput.Close()
    while (!$taskProcess.StandardOutput.EndOfStream) {
        $taskLine = $taskProcess.StandardOutput.ReadLine().Replace($taskSecret,'[REDACTED]')
        Add-Content -LiteralPath (Join-Path $taskRoot 'linux-run.stdout.log') -Value $taskLine -Encoding utf8NoBOM
        Write-Output $taskLine
    }
    $taskProcess.WaitForExit()
    $taskErrors.GetAwaiter().GetResult().Replace($taskSecret,'[REDACTED]') | Set-Content -LiteralPath (Join-Path $taskRoot 'linux-run.stderr.log') -Encoding utf8NoBOM
    $taskCleanup.WslExit=$taskProcess.ExitCode
    if ($taskProcess.ExitCode -ne 0) { throw 'Linux worker acceptance failed; retained stderr and result.json identify the boundary.' }
} catch {
    $taskFailure=$_.Exception.Message.Replace($taskSecret,'[REDACTED]')
    $taskCleanup.Failure=$taskFailure
} finally {
    if (Test-Path -LiteralPath $taskPasswordFile) { Remove-Item -LiteralPath $taskPasswordFile }
    if ($taskStarted -or (Test-Path -LiteralPath (Join-Path $taskData 'postmaster.pid'))) {
        $taskIdentity = & $taskPsql -X -w -h 127.0.0.1 -p $taskPort -U $taskRole -d postgres -Atc "SELECT current_setting('data_directory')"
        if ($LASTEXITCODE -eq 0 -and [IO.Path]::GetFullPath([string]$taskIdentity) -eq [IO.Path]::GetFullPath($taskData) -and (Get-Content -Raw -LiteralPath (Join-Path $taskRoot '.linux87-owner')) -eq $taskRun) {
            & $taskCtl -D $taskData -m fast -w stop *> (Join-Path $taskRoot 'pg-stop.log')
            $taskCleanup.PgStopped=($LASTEXITCODE -eq 0)
        } else { $taskCleanup.CleanupIdentityRejected=$true }
    }
    $taskCleanup.CompletedUtc=[datetime]::UtcNow.ToString('o')
    $taskCleanup | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $taskRoot 'cleanup.json') -Encoding utf8NoBOM
    Write-Output ('Evidence: ' + $taskRoot)
}
if ($taskFailure) { throw $taskFailure }
if (!$taskCleanup.PgStopped) { throw 'Owned PG cleanup did not prove a successful stop.' }
