#requires -Version 7.0
# Runs only against PostgresFixture-created disposable databases; no Roblox HTTP requests.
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
    throw 'Set ROBLOX_TRENDS_TEST_CONNECTION for disposable PostgreSQL tests (CREATE DATABASE privilege).'
}
Push-Location $repo
try {
    & $dotnet build RobloxTrendsWebApi.sln --nologo
    if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
    & $dotnet test tests/Roblox.Trends.Persistence.Tests/Roblox.Trends.Persistence.Tests.csproj --no-build --nologo `
        --filter 'FullyQualifiedName~DiscoverySourceFixturePipelineTests|FullyQualifiedName~DiscoveryWorkQueueTests|FullyQualifiedName~DiscoveryLatePathReplayTests|FullyQualifiedName~DiscoveryCatalogTests|FullyQualifiedName~DiscoveryQueryGeneratorTests'
    if ($LASTEXITCODE -ne 0) { throw 'Offline discovery PostgreSQL pipeline tests failed.' }
} finally { Pop-Location }
