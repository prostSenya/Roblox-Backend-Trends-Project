#requires -Version 7.0
# Safe, network-free source & API contract test suite. PostgreSQL is not needed for this script.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$dotnet = Join-Path $env:USERPROFILE '.dotnet/dotnet.exe'
if (-not (Test-Path -LiteralPath $dotnet)) { $dotnet = (Get-Command dotnet -ErrorAction Stop).Source }
Push-Location $repo
try {
    & $dotnet test tests/Roblox.Trends.Tests/Roblox.Trends.Tests.csproj --nologo `
        --filter 'FullyQualifiedName~RobloxDiscoveryCandidateAdaptersTests|FullyQualifiedName~RobloxDiscoveryCatalogApiTests|FullyQualifiedName~DiscoveryPathContinuationProjectorTests'
    if ($LASTEXITCODE -ne 0) { throw 'Offline Discovery source/API contract tests failed.' }
} finally { Pop-Location }
