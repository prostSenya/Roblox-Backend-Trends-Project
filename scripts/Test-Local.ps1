[CmdletBinding()]
param([switch]$UnitOnly)

$ErrorActionPreference = 'Stop'
$trendsRepo = Split-Path $PSScriptRoot -Parent
$trendsDotnet = Join-Path $env:USERPROFILE '.dotnet/dotnet.exe'
if ((Test-Path -LiteralPath $trendsDotnet) -eq $false) {
    $trendsDotnet = (Get-Command dotnet -ErrorAction Stop).Source
}
$env:DOTNET_ROOT = Split-Path $trendsDotnet -Parent
$trendsStateFile = Join-Path $env:LOCALAPPDATA 'RobloxTrends/dev-state.json'
if ([string]::IsNullOrWhiteSpace($env:ROBLOX_TRENDS_TEST_CONNECTION) -and (Test-Path -LiteralPath $trendsStateFile)) {
    $env:ROBLOX_TRENDS_TEST_CONNECTION = (Get-Content -Raw -LiteralPath $trendsStateFile | ConvertFrom-Json).ConnectionString
}
Push-Location $trendsRepo
try {
    if ($UnitOnly) {
        $trendsTestProjects = @('tests/Roblox.Trends.Tests/Roblox.Trends.Tests.csproj', 'tests/Roblox.Trends.Cache.Tests/Roblox.Trends.Cache.Tests.csproj', 'tests/Roblox.Trends.Export.Tests/Roblox.Trends.Export.Tests.csproj')
        foreach ($trendsTestProject in $trendsTestProjects) {
            & $trendsDotnet test $trendsTestProject --nologo --filter 'Category!=Integration'
            if ($LASTEXITCODE -ne 0) { throw "Tests failed: $trendsTestProject" }
        }
    } else {
        if ([string]::IsNullOrWhiteSpace($env:ROBLOX_TRENDS_TEST_CONNECTION)) {
            throw 'Set ROBLOX_TRENDS_TEST_CONNECTION to a PostgreSQL connection with disposable database creation rights, or use -UnitOnly.'
        }
        & $trendsDotnet test RobloxTrendsWebApi.sln --nologo
        if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }
    }
} finally {
    Pop-Location
}
