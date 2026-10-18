#requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][Guid]$RunId,
    [ValidateRange(1024,65535)][int]$ApiPort = 5167
)

$ErrorActionPreference = 'Stop'
$stateFile = Join-Path $env:LOCALAPPDATA 'RobloxTrends/dev-state.json'
if (-not (Test-Path -LiteralPath $stateFile)) { throw 'Missing dev-state.json: configure local PostgreSQL first.' }
$state = Get-Content -Raw -LiteralPath $stateFile | ConvertFrom-Json
$psql = Join-Path $state.BinaryDirectory 'psql.exe'
if (-not (Test-Path -LiteralPath $psql)) { throw 'psql.exe not found at configured PostgreSQL binary directory.' }
$connectionString = [string]$state.ConnectionString
$dbName = [regex]::Match($connectionString, '(?i)(?:^|;)Database=([^;]+)').Groups[1].Value
$password = [regex]::Match($connectionString, '(?i)(?:^|;)Password=([^;]+)').Groups[1].Value
if (-not $dbName -or -not $password) { throw 'The local connection string is missing Database or Password.' }
$oldPassword = $env:PGPASSWORD
try {
    $run = Invoke-RestMethod -Method Get -Uri "http://127.0.0.1:$ApiPort/api/v1/roblox/discovery/runs/$RunId" -TimeoutSec 15
    $job = Invoke-RestMethod -Method Get -Uri "http://127.0.0.1:$ApiPort/api/v1/roblox/discovery/jobs/$RunId" -TimeoutSec 15
    if ($job.status -ne 'completed' -or $run.id -ne "$RunId" -or $job.runId -ne "$RunId") {
        throw 'API job/run identity or completion state is inconsistent.'
    }
    $env:PGPASSWORD = $password
    # Only a validated GUID is interpolated. This is a read-only verification, never a cleanup or reset.
    $sql = "SELECT j.status, r.status, r.unique_game_count, jsonb_array_length(r.content_json->'universeIds'), r.persisted_at_utc IS NOT NULL FROM jobs j JOIN roblox_discovery_runs r ON r.id = j.job_id WHERE j.job_id = '$RunId';"
    $result = @(& $psql -h 127.0.0.1 -p $state.Port -U trends -d $dbName -v ON_ERROR_STOP=1 -At -F '|' -c $sql)
    if ($LASTEXITCODE -ne 0 -or $result.Count -ne 1) { throw 'SQL query failed or returned no matching row.' }
    $columns = $result[0] -split '\|'
    if ($columns.Count -ne 5 -or $columns[0] -ne 'completed' -or $columns[1] -ne $run.status -or
        [int]$columns[2] -ne @($run.universeIds).Count -or [int]$columns[3] -ne @($run.universeIds).Count -or $columns[4] -ne 't') {
        throw 'API and persisted PostgreSQL discovery evidence disagree.'
    }
    [pscustomobject]@{
        Verified = $true
        RunId = "$RunId"
        JobStatus = $job.status
        DiscoveryStatus = $run.status
        UniverseIds = @($run.universeIds).Count
        PostgreSqlRow = $true
        PersistedAtUtc = $run.persistedAtUtc
        ExpiresAtUtc = $run.expiresAtUtc
    } | Format-List
} finally {
    $env:PGPASSWORD = $oldPassword
}
