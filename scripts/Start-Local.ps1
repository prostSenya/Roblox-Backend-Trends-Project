#requires -Version 7.0
[CmdletBinding()]
param(
    [ValidateSet('api', 'collection', 'analysis', 'scheduler', 'cleanup', 'export')]
    [string]$Role = 'api',
    [ValidateSet('roblox', 'youtube', 'tiktok', 'google_trends', 'wordstat')]
    [string]$SourceId = 'roblox',
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',
    [switch]$NoBuild,
    [switch]$ValidateOnly
)

$ErrorActionPreference = 'Stop'
$trendsRepo = Split-Path $PSScriptRoot -Parent
. (Join-Path $PSScriptRoot 'Local-PostgresConfiguration.ps1')
$trendsDatabase = Get-LocalPostgresConfiguration -Repository $trendsRepo
$trendsPreflight = Get-LocalPostgresPreflight -Configuration $trendsDatabase -Repository $trendsRepo
$trendsPreflight | Add-Member -NotePropertyName ApiProfile -NotePropertyValue 'LocalDesktop'
$trendsPreflight | Add-Member -NotePropertyName ProcessStarted -NotePropertyValue $false
if ($ValidateOnly) {
    $trendsPreflight
    return
}
if ($trendsPreflight.SchemaReady -eq $false) {
    throw "The local schema has $($trendsPreflight.AppliedCount)/$($trendsPreflight.ExpectedCount) migrations. Review Apply-LocalMigrations.ps1 -WhatIf before starting."
}

$trendsDotnet = Join-Path $env:USERPROFILE '.dotnet/dotnet.exe'
if ((Test-Path -LiteralPath $trendsDotnet -PathType Leaf) -eq $false) {
    $trendsDotnet = (Get-Command dotnet -ErrorAction Stop).Source
}
$trendsEnvironment = @{
    DOTNET_ROOT = Split-Path $trendsDotnet -Parent
    DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    ConnectionStrings__Trends = [System.Net.NetworkCredential]::new('', $trendsDatabase.Connection).Password
    ASPNETCORE_ENVIRONMENT = 'Development'
    DOTNET_ENVIRONMENT = 'Development'
    RobloxTrends__LocalDesktop = 'true'
    RemoteAccess__AuthEnabled = 'false'
}
$trendsPreviousEnvironment = @{}
Push-Location $trendsRepo
try {
    foreach ($trendsName in $trendsEnvironment.Keys) {
        $trendsPreviousEnvironment[$trendsName] = [Environment]::GetEnvironmentVariable($trendsName, 'Process')
        [Environment]::SetEnvironmentVariable($trendsName, $trendsEnvironment[$trendsName], 'Process')
    }
    $trendsProject = if ($Role -eq 'api') {
        'RobloxTrendsWebApi/RobloxTrendsWebApi.csproj'
    } else { 'src/Roblox.Trends.Worker/Roblox.Trends.Worker.csproj' }
    $trendsArguments = @('run', '--project', $trendsProject, '--configuration', $Configuration, '--no-launch-profile')
    if ($NoBuild) { $trendsArguments += '--no-build' }
    if ($Role -eq 'api') {
        # CLI flags take precedence over existing appsettings/environment profile values.
        $trendsArguments += @('--', '--urls', 'http://127.0.0.1:5167', '--RobloxTrends:LocalDesktop', 'true', '--RemoteAccess:AuthEnabled', 'false')
    } else {
        $trendsArguments += @('--', '--Worker:Role', $Role, '--Worker:SourceId', $SourceId)
    }
    & $trendsDotnet @trendsArguments
    if ($LASTEXITCODE -ne 0) { throw "The $Role process exited with code $LASTEXITCODE." }
} finally {
    foreach ($trendsName in $trendsPreviousEnvironment.Keys) {
        [Environment]::SetEnvironmentVariable($trendsName, $trendsPreviousEnvironment[$trendsName], 'Process')
    }
    $trendsEnvironment.ConnectionStrings__Trends = $null
    Pop-Location
}
