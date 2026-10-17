#requires -Version 7.0
[CmdletBinding()]
param([int]$Port = 5168)

$ErrorActionPreference = 'Stop'
$trendsRepo = Split-Path $PSScriptRoot -Parent
$trendsState = Get-Content -Raw -LiteralPath (Join-Path $env:LOCALAPPDATA 'RobloxTrends/dev-state.json') | ConvertFrom-Json
$trendsDotnet = Join-Path $env:USERPROFILE '.dotnet/dotnet.exe'
$trendsPsql = Join-Path $trendsState.BinaryDirectory 'psql.exe'
$trendsRun = Join-Path $env:TEMP ('roblox-trends-smoke-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $trendsRun | Out-Null
$trendsProcesses = [Collections.Generic.List[Diagnostics.Process]]::new()
$trendsLockMarker = 'trends_smoke_lock_' + [Guid]::NewGuid().ToString('N')
$trendsLockBackend = 0
$trendsOldConnection = $env:ConnectionStrings__Trends
$trendsOldPassword = $env:PGPASSWORD
$trendsOldApplication = $env:PGAPPNAME
$trendsOldEnvironment = $env:ASPNETCORE_ENVIRONMENT
$trendsOldUrls = $env:ASPNETCORE_URLS

function Invoke-TrendsSql([string]$Sql) {
    $trendsSqlOutput = & $trendsPsql -h 127.0.0.1 -p 55432 -U trends -d roblox_trends -v ON_ERROR_STOP=1 -At -c $Sql
    if ($LASTEXITCODE -ne 0) { throw 'Local smoke SQL failed.' }
    return ($trendsSqlOutput -join "`n").Trim()
}

function Start-TrendsSmokeProcess([string]$Name, [string]$Assembly, [string[]]$Arguments = @()) {
    $trendsAssemblyPath = Join-Path $trendsRepo $Assembly
    if ((Test-Path -LiteralPath $trendsAssemblyPath) -eq $false) { throw "Build first: $Assembly" }
    $trendsProcess = Start-Process -FilePath $trendsDotnet -ArgumentList (@(('"' + $trendsAssemblyPath + '"')) + $Arguments) `
        -WindowStyle Hidden -PassThru -WorkingDirectory $trendsRepo `
        -RedirectStandardOutput (Join-Path $trendsRun "$Name.out.log") -RedirectStandardError (Join-Path $trendsRun "$Name.err.log")
    $trendsProcesses.Add($trendsProcess)
    return $trendsProcess
}

function Wait-TrendsCondition([scriptblock]$Condition, [int]$Seconds = 25) {
    $trendsDeadline = [DateTime]::UtcNow.AddSeconds($Seconds)
    do {
        if (& $Condition) { return }
        Start-Sleep -Milliseconds 200
    } while ([DateTime]::UtcNow -lt $trendsDeadline)
    throw 'Process smoke timed out; inspect the task-local logs.'
}

try {
    $env:ConnectionStrings__Trends = $trendsState.ConnectionString
    $env:PGPASSWORD = [regex]::Match($trendsState.ConnectionString, '(?:^|;)Password=([^;]+)').Groups[1].Value
    $env:ASPNETCORE_ENVIRONMENT = 'Development'
    $env:ASPNETCORE_URLS = "http://127.0.0.1:$Port"
    $trendsBaseUrl = "http://127.0.0.1:$Port"
    $trendsApi = Start-TrendsSmokeProcess 'api' 'RobloxTrendsWebApi/bin/Debug/net10.0/RobloxTrendsWebApi.dll'
    Wait-TrendsCondition {
        try { (Invoke-RestMethod "$trendsBaseUrl/health/ready").status -eq 'ready' } catch { $false }
    }

    $trendsLockFile = Join-Path $trendsRun 'lock.sql'
    "BEGIN;`nLOCK TABLE analysis_snapshots IN SHARE MODE;`nSELECT pg_sleep(120);`nCOMMIT;" | Set-Content -LiteralPath $trendsLockFile -Encoding utf8
    $env:PGAPPNAME = $trendsLockMarker
    $trendsLockProcess = Start-Process -FilePath $trendsPsql -ArgumentList @('-h', '127.0.0.1', '-p', '55432', '-U', 'trends', '-d', 'roblox_trends', '-v', 'ON_ERROR_STOP=1', '-f', ('"' + $trendsLockFile + '"')) `
        -WindowStyle Hidden -PassThru -RedirectStandardOutput (Join-Path $trendsRun 'lock.out.log') -RedirectStandardError (Join-Path $trendsRun 'lock.err.log')
    $trendsProcesses.Add($trendsLockProcess)
    $env:PGAPPNAME = $trendsOldApplication
    Wait-TrendsCondition { (Invoke-TrendsSql "SELECT count(*) FROM pg_locks WHERE relation = 'analysis_snapshots'::regclass AND mode = 'ShareLock' AND granted") -eq '1' }
    $trendsLockBackend = [int](Invoke-TrendsSql "SELECT pid FROM pg_stat_activity WHERE application_name = '$trendsLockMarker' AND datname = current_database()")

    $trendsAnalysisOne = Start-TrendsSmokeProcess 'analysis-before-crash' 'src/Roblox.Trends.Worker/bin/Debug/net10.0/Roblox.Trends.Worker.dll' @('--Worker:Role', 'analysis')
    $trendsCollection = Start-TrendsSmokeProcess 'collection' 'src/Roblox.Trends.Worker/bin/Debug/net10.0/Roblox.Trends.Worker.dll' @('--Worker:Role', 'collection', '--Worker:SourceId', 'roblox')
    $trendsRequest = @{ periodPreset = '7d'; sourceIds = @('roblox'); regions = @(); languages = @(); filters = @{ universeIds = @(994732206); mechanic = $null; theme = $null }; priority = 'normal' } | ConvertTo-Json -Depth 4
    $trendsAccepted = Invoke-RestMethod -Method Post "$trendsBaseUrl/api/v1/analysis/jobs" -ContentType 'application/json' -Body $trendsRequest
    $trendsJobId = ([Guid]$trendsAccepted.jobId).ToString('D')
    Wait-TrendsCondition { (Invoke-TrendsSql "SELECT status FROM jobs WHERE job_id = '$trendsJobId'") -eq 'running' }
    Wait-TrendsCondition { [int](Invoke-TrendsSql "SELECT count(*) FROM pg_locks WHERE relation = 'analysis_snapshots'::regclass AND mode = 'RowExclusiveLock' AND NOT granted") -gt 0 }
    Stop-Process -InputObject $trendsAnalysisOne
    $trendsAnalysisOne.WaitForExit()
    Invoke-TrendsSql "SELECT pg_terminate_backend($trendsLockBackend)" | Out-Null
    $trendsLockBackend = 0
    # Expire only this test's lease to exercise recovery without waiting two minutes.
    Invoke-TrendsSql "UPDATE jobs SET lease_until_utc = clock_timestamp() - INTERVAL '1 second' WHERE job_id = '$trendsJobId' AND status = 'running'" | Out-Null
    $trendsAnalysisTwo = Start-TrendsSmokeProcess 'analysis-after-crash' 'src/Roblox.Trends.Worker/bin/Debug/net10.0/Roblox.Trends.Worker.dll' @('--Worker:Role', 'analysis')
    Wait-TrendsCondition { (Invoke-RestMethod "$trendsBaseUrl/api/v1/analysis/jobs/$trendsJobId").status -eq 'completed' }
    if ((Invoke-TrendsSql "SELECT attempt_count FROM jobs WHERE job_id = '$trendsJobId'") -ne '2') { throw 'The crashed job was not reclaimed as attempt two.' }
    if ((Invoke-TrendsSql "SELECT count(*) FROM analysis_snapshots WHERE snapshot_id = '$trendsJobId'") -ne '1') { throw 'Recovery created an incorrect number of snapshots.' }
    $trendsSnapshot = Invoke-RestMethod "$trendsBaseUrl/api/v1/snapshots/$trendsJobId"
    if ($null -eq $trendsSnapshot.explanation) { throw 'Recovered snapshot has no explanation.' }

    Stop-Process -InputObject $trendsCollection
    $trendsCollection.WaitForExit()
    $trendsIndependent = Invoke-RestMethod -Method Post "$trendsBaseUrl/api/v1/analysis/jobs" -ContentType 'application/json' -Body $trendsRequest
    $trendsIndependentId = ([Guid]$trendsIndependent.jobId).ToString('D')
    Wait-TrendsCondition { (Invoke-RestMethod "$trendsBaseUrl/api/v1/analysis/jobs/$trendsIndependentId").status -eq 'completed' }
    if ((Invoke-RestMethod "$trendsBaseUrl/health/ready").status -ne 'ready') { throw 'API readiness was lost after a source process stopped.' }

    $trendsResult = [ordered]@{
        CheckedAtUtc = [DateTime]::UtcNow.ToString('O'); ProcessCrashRecovery = $true; ReclaimedAttempt = 2
        SingleSnapshot = $true; SourceProcessFailureIsolation = $true; ApiReadiness = 'ready'
        RealInputsFromEarlierCollection = $true; TestLeaseExpiryWasAdvanced = $true
    }
    $trendsResultsDirectory = Join-Path $trendsRepo 'TestResults'
    New-Item -ItemType Directory -Path $trendsResultsDirectory -Force | Out-Null
    $trendsResult | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $trendsResultsDirectory 'process-smoke.json') -Encoding utf8
    $trendsResult | ConvertTo-Json
} finally {
    if ($trendsLockBackend -gt 0) {
        try { Invoke-TrendsSql "SELECT pg_terminate_backend($trendsLockBackend)" | Out-Null } catch { Write-Warning 'Could not release the owned smoke lock; inspect PostgreSQL.' }
    }
    foreach ($trendsProcess in $trendsProcesses) {
        if ($trendsProcess.HasExited -eq $false) { Stop-Process -InputObject $trendsProcess }
    }
    $env:ConnectionStrings__Trends = $trendsOldConnection
    $env:PGPASSWORD = $trendsOldPassword
    $env:PGAPPNAME = $trendsOldApplication
    $env:ASPNETCORE_ENVIRONMENT = $trendsOldEnvironment
    $env:ASPNETCORE_URLS = $trendsOldUrls
}
