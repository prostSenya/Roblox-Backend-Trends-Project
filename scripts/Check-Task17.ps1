#requires -Version 7.0
[CmdletBinding()]
param([switch]$LiveSmoke)

$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$dotnet = Join-Path $env:USERPROFILE '.dotnet/dotnet.exe'
if (-not (Test-Path -LiteralPath $dotnet)) { $dotnet = (Get-Command dotnet -ErrorAction Stop).Source }
Push-Location $repo
try {
    & $dotnet build .\RobloxTrendsWebApi.sln --nologo
    if ($LASTEXITCODE -ne 0) { throw 'Task 17 build failed.' }
    $projects = @(
        'tests/Roblox.Trends.Tests/Roblox.Trends.Tests.csproj',
        'tests/Roblox.Trends.Persistence.Tests/Roblox.Trends.Persistence.Tests.csproj',
        'tests/Roblox.Trends.Cache.Tests/Roblox.Trends.Cache.Tests.csproj',
        'tests/Roblox.Trends.Export.Tests/Roblox.Trends.Export.Tests.csproj'
    )
    foreach ($project in $projects) {
        & $dotnet test $project --no-build --nologo
        if ($LASTEXITCODE -ne 0) { throw "Task 17 tests failed in $project." }
    }
    if ($LiveSmoke) {
        & (Join-Path $PSScriptRoot 'Test-RobloxChartsDiscovery.ps1')
        if ($LASTEXITCODE -ne 0) { throw 'Live Charts/API/PostgreSQL smoke test failed.' }
    }
    Write-Output "Task 17 checks passed. LiveSmoke=$LiveSmoke"
} finally {
    Pop-Location
}
