[CmdletBinding()]
param(
    [string]$Configuration = 'Debug',
    [string]$PostgresBin = 'C:/Program Files/PostgreSQL/17/bin',
    [string]$Filter = 'FullyQualifiedName~UniverseScan|FullyQualifiedName~UniverseCandidate|FullyQualifiedName~CatalogStatistics|FullyQualifiedName~CandidateMonitoring|FullyQualifiedName~DiscoveryCatalog|FullyQualifiedName~ModelSnapshot|FullyQualifiedName~LocalQuotaWorker|FullyQualifiedName~AutomaticMonitoring|FullyQualifiedName~SchedulerControlAndCatalogBrowse|FullyQualifiedName~RetainedQualificationSummary',
    [switch]$NoBuild,
    [switch]$QuotaRegression
)

$ErrorActionPreference = 'Stop'
$scanRepo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$scanRun = [guid]::NewGuid().ToString('N')
$scanRoot = Join-Path $scanRepo "artifacts/verification/task94/$scanRun"
$scanData = Join-Path $scanRoot 'pg-data'
$scanRole = 'scan94_' + $scanRun.Substring(0, 12)
$scanCtl = Join-Path $PostgresBin 'pg_ctl.exe'
$scanPsql = Join-Path $PostgresBin 'psql.exe'
$scanStarted = $false
$scanPreviousConnection = $env:ROBLOX_TRENDS_TEST_CONNECTION
$scanResult = [ordered]@{ RunId=$scanRun; UserDatabaseTouched=$false; ProviderRequests=0; BuildExit=$null; TestsExit=$null; PgStopped=$false }
$scanFailure = $null

if (!(Test-Path -LiteralPath $scanCtl) -or !(Test-Path -LiteralPath $scanPsql)) {
    throw 'Existing PostgreSQL tools are required. This script does not install software.'
}
$scanListener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
$scanListener.Start()
$scanPort = $scanListener.LocalEndpoint.Port
$scanListener.Stop()
New-Item -ItemType Directory -Path $scanRoot | Out-Null
$scanOwner = [Security.Principal.WindowsIdentity]::GetCurrent().Name
& icacls.exe $scanRoot /inheritance:r /grant:r ($scanOwner + ':(OI)(CI)F') *> (Join-Path $scanRoot 'acl.log')
if ($LASTEXITCODE -ne 0) { throw 'Cannot restrict the owned fixture directory.' }
Set-Content -LiteralPath (Join-Path $scanRoot '.task94-owner') -Value $scanRun -NoNewline

Push-Location $scanRepo
try {
    if (!$NoBuild) {
        & dotnet build RobloxTrendsWebApi.sln -c $Configuration --no-restore *> (Join-Path $scanRoot 'build.log')
        $scanResult.BuildExit = $LASTEXITCODE
        if ($LASTEXITCODE -ne 0) { throw 'Build failed; inspect build.log.' }
    }
    & (Join-Path $PostgresBin 'initdb.exe') -D $scanData -U $scanRole --encoding=UTF8 --no-locale --auth=trust *> (Join-Path $scanRoot 'pg-init.log')
    if ($LASTEXITCODE -ne 0) { throw 'Owned PostgreSQL initialization failed.' }
    @"
listen_addresses = '127.0.0.1'
port = $scanPort
max_connections = 100
shared_buffers = '32MB'
log_statement = 'none'
"@ | Add-Content -LiteralPath (Join-Path $scanData 'postgresql.conf') -Encoding utf8NoBOM
    @"
host all $scanRole 127.0.0.1/32 trust
host all all 0.0.0.0/0 reject
host all all ::0/0 reject
"@ | Set-Content -LiteralPath (Join-Path $scanData 'pg_hba.conf') -Encoding utf8NoBOM
    $scanStarter = Start-Process -FilePath $scanCtl -ArgumentList @('-D',('"'+$scanData+'"'),'-l',('"'+(Join-Path $scanRoot 'pg-server.log')+'"'),'-w','start') -WindowStyle Hidden -PassThru -RedirectStandardOutput (Join-Path $scanRoot 'pg-start.stdout.log') -RedirectStandardError (Join-Path $scanRoot 'pg-start.stderr.log')
    if (!$scanStarter.WaitForExit(15000) -or $scanStarter.ExitCode -ne 0) { throw 'Owned PostgreSQL start failed.' }
    $scanStarted = $true
    $scanIdentity = & $scanPsql -X -w -h 127.0.0.1 -p $scanPort -U $scanRole -d postgres -Atc "SELECT current_setting('data_directory')"
    if ($LASTEXITCODE -ne 0 -or [IO.Path]::GetFullPath([string]$scanIdentity) -ne [IO.Path]::GetFullPath($scanData)) { throw 'Owned PostgreSQL identity mismatch.' }
    & $scanPsql -X -w -h 127.0.0.1 -p $scanPort -U $scanRole -d postgres -v ON_ERROR_STOP=1 -c "CREATE DATABASE $scanRole" *> (Join-Path $scanRoot 'pg-create.log')
    if ($LASTEXITCODE -ne 0) { throw 'Cannot create owned SQL deployment test database.' }
    foreach ($scanPass in 1..2) {
        & $scanPsql -X -w -h 127.0.0.1 -p $scanPort -U $scanRole -d $scanRole -v ON_ERROR_STOP=1 -f (Join-Path $scanRepo 'src/Roblox.Trends.Infrastructure.Persistence/Migrations/deploy.sql') *> (Join-Path $scanRoot "deploy-$scanPass.log")
        if ($LASTEXITCODE -ne 0) { throw "Idempotent deployment SQL failed on pass $scanPass." }
    }
    $scanMigrationCount = & $scanPsql -X -w -h 127.0.0.1 -p $scanPort -U $scanRole -d $scanRole -Atc 'SELECT COUNT(*) FROM "__EFMigrationsHistory"'
    if ($LASTEXITCODE -ne 0) { throw 'Cannot verify owned deployment migration count.' }
    $scanResult.DeploymentMigrationCount = [int]$scanMigrationCount
    $scanResult.DeploymentPasses = 2
    $env:ROBLOX_TRENDS_TEST_CONNECTION = "Host=127.0.0.1;Port=$scanPort;Database=postgres;Username=$scanRole;Pooling=false"
    & dotnet test tests/Roblox.Trends.Persistence.Tests/Roblox.Trends.Persistence.Tests.csproj -c $Configuration --no-build --no-restore --filter $Filter --logger "trx;LogFileName=tests.trx" --results-directory $scanRoot *> (Join-Path $scanRoot 'tests.log')
    $scanResult.TestsExit = $LASTEXITCODE
    if ($LASTEXITCODE -ne 0) { throw 'Universe scan tests failed; inspect tests.log and tests.trx.' }
    if ($QuotaRegression) {
        # The one-second deferral floor is checked without parallel database-creation pressure.
        & dotnet test tests/Roblox.Trends.Persistence.Tests/Roblox.Trends.Persistence.Tests.csproj -c $Configuration --no-build --no-restore --filter 'FullyQualifiedName~JobPermitDeferralTests' --logger "trx;LogFileName=quota-tests.trx" --results-directory $scanRoot *> (Join-Path $scanRoot 'quota-tests.log')
        $scanResult.QuotaTestsExit = $LASTEXITCODE
        if ($LASTEXITCODE -ne 0) { throw 'Isolated quota regression failed; inspect quota-tests.log.' }
    }
} catch {
    $scanFailure = $_.Exception.Message
    $scanResult.Failure = $scanFailure
} finally {
    $env:ROBLOX_TRENDS_TEST_CONNECTION = $scanPreviousConnection
    if ($scanStarted -or (Test-Path -LiteralPath (Join-Path $scanData 'postmaster.pid'))) {
        $scanIdentity = & $scanPsql -X -w -h 127.0.0.1 -p $scanPort -U $scanRole -d postgres -Atc "SELECT current_setting('data_directory')"
        $scanMarker = Get-Content -Raw -LiteralPath (Join-Path $scanRoot '.task94-owner')
        if ($LASTEXITCODE -eq 0 -and [IO.Path]::GetFullPath([string]$scanIdentity) -eq [IO.Path]::GetFullPath($scanData) -and $scanMarker -eq $scanRun) {
            & $scanCtl -D $scanData -m fast -w stop *> (Join-Path $scanRoot 'pg-stop.log')
            $scanResult.PgStopped = $LASTEXITCODE -eq 0
        }
        if (!$scanResult.PgStopped) { $scanFailure = 'Owned PostgreSQL cleanup could not be confirmed.' }
    }
    $scanResult | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $scanRoot 'acceptance.json') -Encoding utf8NoBOM
    Pop-Location
}
Write-Output "Task 94 verification: $scanRoot"
if ($scanFailure) { throw $scanFailure }
