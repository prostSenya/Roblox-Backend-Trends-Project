[CmdletBinding()]
param(
    [ValidateSet('api', 'collection', 'analysis', 'scheduler', 'cleanup', 'export')]
    [string]$Role = 'api',
    [ValidateSet('roblox', 'youtube', 'tiktok', 'google_trends', 'wordstat')]
    [string]$SourceId = 'roblox',
    [switch]$NoBuild
)

$ErrorActionPreference = 'Stop'
$trendsRepo = Split-Path $PSScriptRoot -Parent
$trendsDotnet = Join-Path $env:USERPROFILE '.dotnet/dotnet.exe'
if ((Test-Path -LiteralPath $trendsDotnet) -eq $false) {
    $trendsDotnet = (Get-Command dotnet -ErrorAction Stop).Source
}
$env:DOTNET_ROOT = Split-Path $trendsDotnet -Parent
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$trendsStateFile = Join-Path $env:LOCALAPPDATA 'RobloxTrends/dev-state.json'
if ([string]::IsNullOrWhiteSpace($env:ConnectionStrings__Trends) -and (Test-Path -LiteralPath $trendsStateFile)) {
    $env:ConnectionStrings__Trends = (Get-Content -Raw -LiteralPath $trendsStateFile | ConvertFrom-Json).ConnectionString
}
if ([string]::IsNullOrWhiteSpace($env:ConnectionStrings__Trends)) {
    throw 'Set ConnectionStrings__Trends to your PostgreSQL connection. Apply the managed migration before starting.'
}

Push-Location $trendsRepo
try {
    if ($Role -eq 'api') {
        $env:ASPNETCORE_ENVIRONMENT = 'Development'
        $trendsProject = 'RobloxTrendsWebApi/RobloxTrendsWebApi.csproj'
    } else {
        $trendsProject = 'src/Roblox.Trends.Worker/Roblox.Trends.Worker.csproj'
    }
    $trendsArguments = @('run', '--project', $trendsProject, '--no-launch-profile')
    if ($NoBuild) { $trendsArguments += '--no-build' }
    if ($Role -eq 'api') {
        $trendsArguments += @('--urls', 'http://127.0.0.1:5167')
    } else {
        $trendsArguments += @('--', '--Worker:Role', $Role, '--Worker:SourceId', $SourceId)
    }
    & $trendsDotnet @trendsArguments
    if ($LASTEXITCODE -ne 0) { throw "The $Role process exited with code $LASTEXITCODE." }
} finally {
    Pop-Location
}
