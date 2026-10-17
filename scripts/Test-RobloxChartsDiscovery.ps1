#requires -Version 7.0
[CmdletBinding()]
param([int]$Port = 5169)

$ErrorActionPreference = 'Stop'
if ($Port -lt 1024 -or $Port -gt 65535) { throw 'Invalid loopback port.' }
$trendsRepo = Split-Path $PSScriptRoot -Parent
$trendsState = Get-Content -Raw -LiteralPath (Join-Path $env:LOCALAPPDATA 'RobloxTrends/dev-state.json') | ConvertFrom-Json
$trendsDotnet = Join-Path $env:USERPROFILE '.dotnet/dotnet.exe'
$trendsPsql = Join-Path $trendsState.BinaryDirectory 'psql.exe'
$trendsDbName = 'trends_charts_smoke_' + [guid]::NewGuid().ToString('N')
if ($trendsDbName -notmatch '^trends_charts_smoke_[a-f0-9]{32}$') { throw 'Invalid disposable database name.' }
$trendsResults = Join-Path $trendsRepo 'TestResults'
$trendsLogs = Join-Path $trendsResults $trendsDbName
New-Item -ItemType Directory -Path $trendsLogs -Force | Out-Null
$trendsProcesses = [Collections.Generic.List[Diagnostics.Process]]::new()
if ([System.Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners().Port -contains $Port) { throw 'Smoke loopback port is already in use.' }
$trendsCreated = $false
$trendsOldConnection = $env:ConnectionStrings__Trends
$trendsOldPassword = $env:PGPASSWORD
$trendsOldEnvironment = $env:ASPNETCORE_ENVIRONMENT
$trendsOldUrls = $env:ASPNETCORE_URLS

function Invoke-ChartsSmokeSql([string]$Database, [string]$Sql) {
    $trendsSqlResult = & $trendsPsql -h 127.0.0.1 -p $trendsState.Port -U trends -d $Database -v ON_ERROR_STOP=1 -At -c $Sql
    if ($LASTEXITCODE -ne 0) { throw 'Charts smoke SQL failed; inspect the local logs.' }
    return ($trendsSqlResult -join "`n").Trim()
}

function Start-ChartsSmokeProcess([string]$Name, [string]$Assembly, [string[]]$ExtraArguments = @()) {
    $trendsAssemblyPath = Join-Path $trendsRepo $Assembly
    if (-not (Test-Path -LiteralPath $trendsAssemblyPath)) { throw "Build first: $Assembly" }
    $trendsProcess = Start-Process -FilePath $trendsDotnet -ArgumentList (@(('"' + $trendsAssemblyPath + '"')) + $ExtraArguments) `
        -WindowStyle Hidden -PassThru -WorkingDirectory $trendsRepo `
        -RedirectStandardOutput (Join-Path $trendsLogs "$Name.out.log") -RedirectStandardError (Join-Path $trendsLogs "$Name.err.log")
    $trendsProcesses.Add($trendsProcess)
    return $trendsProcess
}

function Wait-ChartsSmoke([scriptblock]$Condition, [int]$Seconds = 25) {
    $trendsDeadline = [DateTime]::UtcNow.AddSeconds($Seconds)
    do {
        if (& $Condition) { return }
        Start-Sleep -Milliseconds 250
    } while ([DateTime]::UtcNow -lt $trendsDeadline)
    throw 'Charts smoke timed out; inspect task-local logs.'
}

try {
    $env:PGPASSWORD = [regex]::Match($trendsState.ConnectionString, '(?:^|;)Password=([^;]+)').Groups[1].Value
    Invoke-ChartsSmokeSql 'postgres' "CREATE DATABASE $trendsDbName" | Out-Null
    $trendsCreated = $true
    $trendsMigration = Join-Path $trendsRepo 'src/Roblox.Trends.Infrastructure.Persistence/Migrations/deploy.sql'
    & $trendsPsql -h 127.0.0.1 -p $trendsState.Port -U trends -d $trendsDbName -v ON_ERROR_STOP=1 -f $trendsMigration *> (Join-Path $trendsLogs 'migration.log')
    if ($LASTEXITCODE -ne 0) { throw 'Disposable charts database migration failed.' }
    $env:ConnectionStrings__Trends = [regex]::Replace($trendsState.ConnectionString, '(?i)Database=[^;]+', ('Database=' + $trendsDbName))
    if ($env:ConnectionStrings__Trends -notmatch ('(?i)(?:^|;)Database=' + $trendsDbName + '(?:;|$)')) { throw 'Disposable connection validation failed.' }
    $env:ASPNETCORE_ENVIRONMENT = 'Development'
    $env:ASPNETCORE_URLS = "http://127.0.0.1:$Port"
    $trendsBaseUrl = "http://127.0.0.1:$Port"
    $trendsApi = Start-ChartsSmokeProcess 'api' 'RobloxTrendsWebApi/bin/Debug/net10.0/RobloxTrendsWebApi.dll'
    Wait-ChartsSmoke {
        if ($trendsApi.HasExited) { throw 'Smoke API process exited before readiness.' }
        (Get-Content -Raw -LiteralPath (Join-Path $trendsLogs 'api.out.log')) -like "*Now listening on: http://127.0.0.1:$Port*"
    }
    Wait-ChartsSmoke { try { (Invoke-RestMethod "$trendsBaseUrl/health/ready" -TimeoutSec 3).status -eq 'ready' } catch { $false } }
    $trendsAccepted = Invoke-RestMethod -Method Post "$trendsBaseUrl/api/v1/roblox/discovery/jobs" -TimeoutSec 5
    $trendsJobId = [guid]$trendsAccepted.jobId
    if ($trendsJobId -eq [guid]::Empty) { throw 'API returned an invalid discovery job.' }
    $trendsWorker = Start-ChartsSmokeProcess 'worker' 'src/Roblox.Trends.Worker/bin/Debug/net10.0/Roblox.Trends.Worker.dll' @('--Worker:Role', 'collection', '--Worker:SourceId', 'roblox')
    $trendsWatch = [Diagnostics.Stopwatch]::StartNew()
    Wait-ChartsSmoke {
        $trendsStatus = Invoke-RestMethod "$trendsBaseUrl/api/v1/roblox/discovery/jobs/$trendsJobId" -TimeoutSec 5
        if ($trendsStatus.status -eq 'failed') { throw "Discovery failed: $($trendsStatus.errorCode)" }
        $trendsStatus.status -eq 'completed'
    } -Seconds 45
    $trendsWatch.Stop()
    $trendsRun = Invoke-RestMethod "$trendsBaseUrl/api/v1/roblox/discovery/runs/$trendsJobId" -TimeoutSec 5
    $trendsListing = Invoke-RestMethod "$trendsBaseUrl/api/v1/roblox/discovery/runs?page=1&pageSize=1" -TimeoutSec 5
    if ($trendsRun.status -ne 'completed' -or @($trendsRun.charts).Count -ne 2 -or @($trendsRun.universeIds).Count -eq 0 -or $trendsListing.totalCount -ne 1) { throw 'Discovery evidence is incomplete; inspect response.' }
    foreach ($trendsChart in $trendsRun.charts) {
        if ($trendsChart.status -ne 'available' -or $trendsChart.coverage -ne 'returned_slice_no_pagination' -or $trendsChart.canConfirmAbsence -or $trendsChart.pageCount -ne 1) { throw 'Unexpected discovery coverage.' }
    }
    $trendsCounts = Invoke-ChartsSmokeSql $trendsDbName 'SELECT (SELECT count(*) FROM roblox_discovery_runs), (SELECT count(*) FROM games), (SELECT count(*) FROM game_observations)'
    if ($trendsCounts -ne '1|0|0') { throw 'Discovery unexpectedly enrolled games or measurements.' }
    $trendsEvidence = [ordered]@{
        CheckedAtUtc = [DateTime]::UtcNow.ToString('O'); JobId = $trendsJobId; Status = $trendsRun.status
        UniqueGameCount = @($trendsRun.universeIds).Count; WorkerElapsedSeconds = [math]::Round($trendsWatch.Elapsed.TotalSeconds, 2)
        Charts = @($trendsRun.charts | ForEach-Object { @{SortId=$_.sortId;Count=@($_.games).Count;AppliedFilters=$_.appliedFilters;Coverage=$_.coverage;CanConfirmAbsence=$_.canConfirmAbsence} })
        PersistedAtUtc = $trendsRun.persistedAtUtc; ExpiresAtUtc = $trendsRun.expiresAtUtc
        DatabaseCounts = $trendsCounts; DisposableDatabase = $true; ExternalUploadPerformed = $false
    }
    $trendsEvidence | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $trendsResults 'charts-live-smoke.json') -Encoding utf8
    $trendsEvidence | ConvertTo-Json -Depth 5
} finally {
    foreach ($trendsProcess in $trendsProcesses) {
        if (-not $trendsProcess.HasExited) { Stop-Process -InputObject $trendsProcess }
    }
    if ($trendsCreated) {
        Invoke-ChartsSmokeSql 'postgres' "DROP DATABASE $trendsDbName WITH (FORCE)" | Out-Null
    }
    $env:ConnectionStrings__Trends = $trendsOldConnection
    $env:PGPASSWORD = $trendsOldPassword
    $env:ASPNETCORE_ENVIRONMENT = $trendsOldEnvironment
    $env:ASPNETCORE_URLS = $trendsOldUrls
}
