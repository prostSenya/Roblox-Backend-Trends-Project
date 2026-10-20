param([switch]$SkipPostgres)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Push-Location $root
try {
    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
        throw 'Requires .NET 10 SDK and dotnet on PATH.'
    }
    dotnet --version
    dotnet build .\RobloxTrendsWebApi.sln --configuration Debug
    if ($LASTEXITCODE -ne 0) { throw 'Backend solution build failed.' }
    if (-not $SkipPostgres) {
        if (-not $env:ROBLOX_TRENDS_TEST_CONNECTION) {
            throw 'Provide ROBLOX_TRENDS_TEST_CONNECTION with disposable database creation rights, or use -SkipPostgres.'
        }
        dotnet test .\tests\Roblox.Trends.Persistence.Tests\Roblox.Trends.Persistence.Tests.csproj --no-build --filter 'FullyQualifiedName~RobloxSharedBudgetTests|FullyQualifiedName~RetainedQualificationSummaryTests'
        if ($LASTEXITCODE -ne 0) { throw 'Shared Roblox budget or qualification integration tests failed.' }
    }
    Write-Host 'Build passed; selected PG tests passed only if not skipped.'
} finally { Pop-Location }
