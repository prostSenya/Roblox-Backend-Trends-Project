#requires -Version 7.0
# Integration tests create/drop a disposable PostgreSQL test database, never the user's data DB.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$dotnet = Join-Path $env:USERPROFILE '.dotnet/dotnet.exe'
if (-not (Test-Path -LiteralPath $dotnet)) { $dotnet = (Get-Command dotnet -ErrorAction Stop).Source }
if ([string]::IsNullOrWhiteSpace($env:ROBLOX_TRENDS_TEST_CONNECTION)) {
    $state = Join-Path $env:LOCALAPPDATA 'RobloxTrends/dev-state.json'
    if (Test-Path -LiteralPath $state) {
        $env:ROBLOX_TRENDS_TEST_CONNECTION = (Get-Content -Raw -LiteralPath $state | ConvertFrom-Json).ConnectionString
    }
}
if ([string]::IsNullOrWhiteSpace($env:ROBLOX_TRENDS_TEST_CONNECTION)) {
    throw 'Set ROBLOX_TRENDS_TEST_CONNECTION to a PostgreSQL user with disposable CREATE DATABASE privileges.'
}
Push-Location $repo
try {
    & $dotnet build RobloxTrendsWebApi.sln --nologo
    if ($LASTEXITCODE -ne 0) { throw 'C# compilation failed.' }
    & $dotnet test tests/Roblox.Trends.Persistence.Tests/Roblox.Trends.Persistence.Tests.csproj --no-build --nologo `
        --filter 'FullyQualifiedName~ChartsMonitoringSchedulerTests|FullyQualifiedName~RobloxDiscoveryStoreTests'
    if ($LASTEXITCODE -ne 0) { throw 'Charts monitoring integration tests failed.' }
} finally { Pop-Location }
