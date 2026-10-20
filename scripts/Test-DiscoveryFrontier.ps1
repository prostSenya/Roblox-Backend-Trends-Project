#requires -Version 7.0
# Non-destructive: migrations and tests run only in PostgresFixture-created disposable databases.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$dotnet = Join-Path $env:USERPROFILE '.dotnet/dotnet.exe'
if (-not (Test-Path -LiteralPath $dotnet)) { $dotnet = (Get-Command dotnet -ErrorAction Stop).Source }
if ([string]::IsNullOrWhiteSpace($env:ROBLOX_TRENDS_TEST_CONNECTION)) {
    $stateFile = Join-Path $env:LOCALAPPDATA 'RobloxTrends/dev-state.json'
    if (Test-Path -LiteralPath $stateFile) {
        $env:ROBLOX_TRENDS_TEST_CONNECTION = (Get-Content -Raw -LiteralPath $stateFile | ConvertFrom-Json).ConnectionString
    }
}
if ([string]::IsNullOrWhiteSpace($env:ROBLOX_TRENDS_TEST_CONNECTION)) {
    throw 'Provide ROBLOX_TRENDS_TEST_CONNECTION with CREATE DATABASE privilege (disposable test DB only).'
}
Push-Location $repo
try {
    & $dotnet build RobloxTrendsWebApi.sln --nologo
    if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
    & $dotnet test tests/Roblox.Trends.Persistence.Tests/Roblox.Trends.Persistence.Tests.csproj --no-build --nologo `
        --filter 'FullyQualifiedName~DiscoveryWorkQueueTests|FullyQualifiedName~DiscoveryLatePathReplayTests|FullyQualifiedName~DiscoveryQueryGeneratorTests|FullyQualifiedName~DiscoveryCatalogTests|FullyQualifiedName~RobloxDiscoveryStoreTests'
    if ($LASTEXITCODE -ne 0) { throw 'Discovery integration tests failed.' }
} finally { Pop-Location }
