#requires -Version 7.0
[CmdletBinding(SupportsShouldProcess=$true, ConfirmImpact='High')]
param()

$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$stateFile = Join-Path $env:LOCALAPPDATA 'RobloxTrends/dev-state.json'
if (-not (Test-Path -LiteralPath $stateFile)) { throw 'Local PostgreSQL dev-state.json not found.' }
$state = Get-Content -Raw -LiteralPath $stateFile | ConvertFrom-Json
$psql = Join-Path $state.BinaryDirectory 'psql.exe'
if (-not (Test-Path -LiteralPath $psql)) { throw 'Configured psql.exe is absent.' }
$cs = [string]$state.ConnectionString
$dbName = [regex]::Match($cs, '(?i)(?:^|;)Database=([^;]+)').Groups[1].Value
$password = [regex]::Match($cs, '(?i)(?:^|;)Password=([^;]+)').Groups[1].Value
if ($dbName -notmatch '^[a-zA-Z_][a-zA-Z0-9_]*$' -or [string]::IsNullOrEmpty($password) -or $state.Port -lt 1024 -or $state.Port -gt 65535) {
    throw 'Unexpected local PostgreSQL connection settings.'
}
$sql = Join-Path $repo 'src/Roblox.Trends.Infrastructure.Persistence/Migrations/deploy.sql'
if ($PSCmdlet.ShouldProcess("local PostgreSQL database $dbName at 127.0.0.1:$($state.Port)", 'Apply versioned additive EF migrations')) {
    $previousPassword = $env:PGPASSWORD
    try {
        $env:PGPASSWORD = $password
        & $psql -h 127.0.0.1 -p ([int]$state.Port) -U trends -d $dbName -v ON_ERROR_STOP=1 -f $sql
        if ($LASTEXITCODE -ne 0) { throw 'SQL migrations failed; no successful completion reported.' }
        Write-Output 'Local migration script completed successfully.'
    } finally { $env:PGPASSWORD = $previousPassword }
}
