[CmdletBinding()]
param(
    [string]$Stage = 'artifacts/task95-server-stage',
    [string]$Output,
    [string]$PythonExecutable = 'python'
)

$ErrorActionPreference = 'Stop'
$smokeRepository = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$smokeStage = if ([IO.Path]::IsPathRooted($Stage)) { [IO.Path]::GetFullPath($Stage) } else { [IO.Path]::GetFullPath((Join-Path $smokeRepository $Stage)) }
if ([string]::IsNullOrWhiteSpace($Output)) {
    $Output = Join-Path $smokeRepository ('artifacts/verification/task97/native-' + [guid]::NewGuid().ToString('N'))
}
$smokeOutput = [IO.Path]::GetFullPath($Output)
foreach ($smokeRequired in @('app/api/RobloxTrendsWebApi', 'app/worker/Roblox.Trends.Worker', 'db/deploy.sql')) {
    if (!(Test-Path -LiteralPath (Join-Path $smokeStage $smokeRequired) -PathType Leaf)) {
        throw ('Published stage is incomplete: ' + $smokeRequired)
    }
}
if (Test-Path -LiteralPath $smokeOutput) { throw 'Choose a new native smoke output directory.' }
Get-Command $PythonExecutable -ErrorAction Stop | Out-Null
Get-Command docker -ErrorAction Stop | Out-Null
& docker --context desktop-linux info --format '{{.OSType}}' *> $null
if ($LASTEXITCODE -ne 0) { throw 'The existing local Docker Linux engine is not ready; no software or WSL distribution is installed by this test.' }
& $PythonExecutable (Join-Path $smokeRepository 'scripts/verification/universe_scan_smoke.py') --package $smokeStage --output $smokeOutput
if ($LASTEXITCODE -ne 0) { throw ('Owned Linux runtime smoke failed; inspect ' + $smokeOutput) }
Write-Output ('Native Linux smoke evidence: ' + $smokeOutput)
