[CmdletBinding()]
param(
    [switch]$UnitOnly,
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug'
)

$ErrorActionPreference = 'Stop'
$trendsRepo = Split-Path $PSScriptRoot -Parent
$trendsDotnet = Join-Path $env:USERPROFILE '.dotnet/dotnet.exe'
if ((Test-Path -LiteralPath $trendsDotnet) -eq $false) {
    $trendsDotnet = (Get-Command dotnet -ErrorAction Stop).Source
}
$env:DOTNET_ROOT = Split-Path $trendsDotnet -Parent
$trendsOriginalTestConnection = $env:ROBLOX_TRENDS_TEST_CONNECTION
$trendsTestConnection = $trendsOriginalTestConnection
$trendsStateFile = Join-Path $env:LOCALAPPDATA 'RobloxTrends/dev-state.json'
if (-not $UnitOnly -and [string]::IsNullOrWhiteSpace($trendsTestConnection) -and (Test-Path -LiteralPath $trendsStateFile)) {
    $trendsTestConnection = (Get-Content -Raw -LiteralPath $trendsStateFile | ConvertFrom-Json).ConnectionString
    if (-not [string]::IsNullOrWhiteSpace($trendsTestConnection)) {
        & (Join-Path $PSScriptRoot 'Start-Postgres.ps1')
    }
}
Push-Location $trendsRepo
try {
    if ($UnitOnly) {
        $trendsTestProjects = @(
            'tests/Roblox.Trends.Tests/Roblox.Trends.Tests.csproj',
            'tests/Roblox.Trends.Contracts.Tests/Roblox.Trends.Contracts.Tests.csproj',
            'tests/Roblox.Trends.Cache.Tests/Roblox.Trends.Cache.Tests.csproj',
            'tests/Roblox.Trends.Export.Tests/Roblox.Trends.Export.Tests.csproj'
        )
        foreach ($trendsTestProject in $trendsTestProjects) {
            & $trendsDotnet test $trendsTestProject -c $Configuration --nologo --filter 'Category!=Integration'
            if ($LASTEXITCODE -ne 0) { throw "Tests failed: $trendsTestProject" }
        }
    } else {
        if ([string]::IsNullOrWhiteSpace($trendsTestConnection)) {
            throw 'Run scripts/Configure-TestPostgres.ps1 to configure your installed PostgreSQL, set ROBLOX_TRENDS_TEST_CONNECTION explicitly, or use -UnitOnly.'
        }
        $env:ROBLOX_TRENDS_TEST_CONNECTION = $trendsTestConnection
        & $trendsDotnet test RobloxTrendsWebApi.sln -c $Configuration --nologo
        if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }
    }
} finally {
    $env:ROBLOX_TRENDS_TEST_CONNECTION = $trendsOriginalTestConnection
    Pop-Location
}
