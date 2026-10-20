param([string]$Configuration = 'Debug')
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw '.NET 10 SDK is required.' }
Push-Location $root
try {
    dotnet restore RobloxTrendsWebApi.sln
    if ($LASTEXITCODE -ne 0) { throw 'Restore failed' }
    dotnet build RobloxTrendsWebApi.sln -c $Configuration --no-restore
    if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
    dotnet test tests/Roblox.Trends.Tests/Roblox.Trends.Tests.csproj -c $Configuration --no-restore --filter 'FullyQualifiedName~GameQualificationEvaluatorTests|FullyQualifiedName~GameGrowthCalculatorTests'
    if ($LASTEXITCODE -ne 0) { throw 'Qualification/unit tests failed' }
    if ($env:ROBLOX_TRENDS_TEST_CONNECTION) {
        dotnet test tests/Roblox.Trends.Persistence.Tests/Roblox.Trends.Persistence.Tests.csproj -c $Configuration --no-restore --filter 'FullyQualifiedName~CandidateMonitoringTests|FullyQualifiedName~GameGrowthReaderTests'
        if ($LASTEXITCODE -ne 0) { throw 'PostgreSQL tests failed' }
    }
    else { Write-Warning 'PostgreSQL tests SKIPPED: ROBLOX_TRENDS_TEST_CONNECTION is not configured.' }
    Write-Host 'Task 19 qualification / 18B targeted command finished.'
}
finally { Pop-Location }
