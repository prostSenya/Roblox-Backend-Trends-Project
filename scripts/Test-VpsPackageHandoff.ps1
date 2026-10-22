[CmdletBinding()]
param([string]$OutputPath)

$ErrorActionPreference = 'Stop'
$handoffRepository = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($OutputPath)) {
    $OutputPath = Join-Path $handoffRepository ('artifacts/verification/task90/handoff-' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff'))
}
$handoffRoot = [System.IO.Path]::GetFullPath($OutputPath)
if (Test-Path -LiteralPath $handoffRoot) { throw 'Choose a new handoff fixture path.' }
$handoffScripts = Join-Path $handoffRoot 'scripts'
$handoffArtifacts = Join-Path $handoffRoot 'artifacts'
New-Item -ItemType Directory -Path $handoffScripts, $handoffArtifacts | Out-Null
$handoffLauncher = Join-Path $handoffScripts 'Deploy-Vps.ps1'
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Deploy-Vps.ps1') -Destination $handoffLauncher
$handoffDescriptor = Join-Path $handoffArtifacts 'VPS-READY.json'
$handoffArchive = Join-Path $handoffArtifacts 'fixture.tar.gz'
[System.IO.File]::WriteAllText($handoffArchive, 'Owned synthetic archive for launcher checksum checks.')
$handoffHash = (Get-FileHash -LiteralPath $handoffArchive -Algorithm SHA256).Hash.ToLowerInvariant()
$handoffChecks = [ordered]@{}

function Write-HandoffDescriptor([string]$Archive, [string]$Hash) {
    @{ Archive = $Archive; Sha256 = $Hash } | ConvertTo-Json | Set-Content -LiteralPath $handoffDescriptor -Encoding UTF8
}

function Assert-HandoffRefused([string]$Name, [string]$ExpectedMessage) {
    $handoffFailure = $null
    try { & $handoffLauncher -CheckOnly }
    catch { $handoffFailure = $_.Exception.Message }
    if ($null -eq $handoffFailure -or -not $handoffFailure.Contains($ExpectedMessage)) {
        throw "Unexpected result for ${Name}: $handoffFailure"
    }
    $handoffChecks[$Name] = $true
}

Write-HandoffDescriptor 'artifacts/fixture.tar.gz' $handoffHash
& $handoffLauncher -CheckOnly
$handoffChecks['valid_descriptor_check_only'] = $true

[System.IO.File]::AppendAllText($handoffArchive, 'tampered')
Assert-HandoffRefused 'changed_archive_refused' 'Archive checksum mismatch'
Write-HandoffDescriptor 'artifacts/fixture.tar.gz' 'invalid'
Assert-HandoffRefused 'invalid_digest_refused' 'Invalid verified-archive descriptor'
Write-HandoffDescriptor '../outside.tar.gz' $handoffHash
Assert-HandoffRefused 'outside_artifacts_refused' 'Invalid verified-archive descriptor'
Remove-Item -LiteralPath $handoffDescriptor
Assert-HandoffRefused 'missing_descriptor_refused' 'verified server archive has not been prepared'

$handoffReady = Join-Path $handoffRepository 'artifacts/VPS-READY.json'
$handoffReadyBefore = (Get-FileHash -LiteralPath $handoffReady -Algorithm SHA256).Hash
$handoffCurrent = Get-Content -LiteralPath $handoffReady -Raw | ConvertFrom-Json
$handoffExistingRoot = (Join-Path $handoffRepository $handoffCurrent.Archive) -replace '\.tar\.gz$', ''
$handoffBuildFailure = $null
try { & (Join-Path $PSScriptRoot 'Build-LinuxServerPackage.ps1') -OutputPath $handoffExistingRoot }
catch { $handoffBuildFailure = $_.Exception.Message }
if ($null -eq $handoffBuildFailure -or -not $handoffBuildFailure.Contains('Output already exists')) {
    throw 'Builder did not refuse an existing output before starting a build.'
}
if ((Get-FileHash -LiteralPath $handoffReady -Algorithm SHA256).Hash -ne $handoffReadyBefore) {
    throw 'Failed build changed the accepted launcher descriptor.'
}
$handoffChecks['existing_output_refused_descriptor_preserved'] = $true
$handoffResult = [ordered]@{ passed = $true; checks = $handoffChecks; vpsConnections = 0; scope = 'Owned synthetic local fixture; CheckOnly only.' }
$handoffResult | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $handoffRoot 'acceptance-manifest.json') -Encoding UTF8
$handoffResult | ConvertTo-Json -Depth 4
