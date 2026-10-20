param(
    [string]$Configuration = 'Debug'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw '.NET 10 SDK is required to test Task 19.' }
if (-not $env:ROBLOX_TRENDS_TEST_CONNECTION) {
    Write-Host 'ROBLOX_TRENDS_TEST_CONNECTION is unset. The PostgreSQL integration tests require a disposable-database admin connection.'
    throw 'Set ROBLOX_TRENDS_TEST_CONNECTION to a PostgreSQL connection permitting CREATE/DROP DATABASE.'
}
Push-Location $root
try {
    dotnet build RobloxTrendsWebApi.sln -c $Configuration --no-restore
    if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
    dotnet test tests/Roblox.Trends.Tests/Roblox.Trends.Tests.csproj -c $Configuration --no-restore --filter FullyQualifiedName~GameGrowthCalculatorTests
    if ($LASTEXITCODE -ne 0) { throw 'Growth domain tests failed' }
    dotnet test tests/Roblox.Trends.Persistence.Tests/Roblox.Trends.Persistence.Tests.csproj -c $Configuration --no-restore --filter FullyQualifiedName~GameGrowthReaderTests
    if ($LASTEXITCODE -ne 0) { throw 'Growth PostgreSQL/API tests failed' }
    Write-Host 'Task 19 targeted tests completed.'
}
finally { Pop-Location }
