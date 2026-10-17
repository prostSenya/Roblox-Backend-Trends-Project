[CmdletBinding()]
param([switch]$Stop)

$ErrorActionPreference = 'Stop'
$trendsRoot = [IO.Path]::GetFullPath((Join-Path $env:LOCALAPPDATA 'RobloxTrends'))
$trendsStateFile = Join-Path $trendsRoot 'dev-state.json'
if ((Test-Path -LiteralPath $trendsStateFile) -eq $false) {
    throw 'Local PostgreSQL state is absent. Install/configure PostgreSQL and set ConnectionStrings__Trends instead.'
}
$trendsState = Get-Content -Raw -LiteralPath $trendsStateFile | ConvertFrom-Json
$trendsData = [IO.Path]::GetFullPath($trendsState.DataDirectory)
$trendsBin = [IO.Path]::GetFullPath($trendsState.BinaryDirectory)
$trendsPrefix = $trendsRoot.TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
if ($trendsData.StartsWith($trendsPrefix, [StringComparison]::OrdinalIgnoreCase) -eq $false -or
    $trendsBin.StartsWith($trendsPrefix, [StringComparison]::OrdinalIgnoreCase) -eq $false -or
    (Test-Path -LiteralPath (Join-Path $trendsData 'PG_VERSION')) -eq $false) {
    throw 'Local PostgreSQL paths do not belong to the configured development tools directory.'
}
$trendsControl = Join-Path $trendsBin 'pg_ctl.exe'
if ($Stop) {
    & $trendsControl -D $trendsData -m fast -w stop
    if ($LASTEXITCODE -ne 0) { throw 'Local PostgreSQL shutdown failed.' }
    return
}
& $trendsControl -D $trendsData status 2>$null
if ($LASTEXITCODE -eq 0) { return }
$trendsPort = [int]$trendsState.Port
if ($trendsPort -lt 1024 -or $trendsPort -gt 65535) { throw 'Invalid local PostgreSQL port.' }
$trendsProcess = Start-Process -FilePath $trendsControl -ArgumentList @(
    '-D', ('"' + $trendsData + '"'), '-l', ('"' + (Join-Path $trendsRoot 'postgres-dev.log') + '"'),
    '-w', '-o', ('"-h 127.0.0.1 -p ' + $trendsPort + '"'), 'start'
) -WindowStyle Hidden -PassThru
# Wait only for pg_ctl; waiting for its whole process tree would also wait for the server.
$trendsProcess.WaitForExit()
if ($trendsProcess.ExitCode -ne 0) { throw 'Local PostgreSQL start failed; inspect the development log.' }
Write-Output "Local PostgreSQL is ready on 127.0.0.1:$trendsPort."
