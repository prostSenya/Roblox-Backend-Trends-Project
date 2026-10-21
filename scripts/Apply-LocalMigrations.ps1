#requires -Version 7.0
[CmdletBinding(SupportsShouldProcess = $true, ConfirmImpact = 'High')]
param(
    [Parameter(Mandatory)][string]$ExpectedDatabase,
    [Parameter(Mandatory)][ValidateRange(1, 65535)][int]$ExpectedPort,
    [Parameter(Mandatory)][string]$ExpectedUsername,
    [ValidatePattern('^[a-fA-F0-9]{64}$')][string]$ExpectedSqlSha256,
    [string]$BackupPath
)

$ErrorActionPreference = 'Stop'
$trendsRepo = Split-Path $PSScriptRoot -Parent
. (Join-Path $PSScriptRoot 'Local-PostgresConfiguration.ps1')
$trendsDatabase = Get-LocalPostgresConfiguration -Repository $trendsRepo
if ($trendsDatabase.Database -cne $ExpectedDatabase -or $trendsDatabase.Port -ne $ExpectedPort -or
    $trendsDatabase.Username -cne $ExpectedUsername) {
    throw 'The resolved local connection does not match the explicitly approved database, port and user.'
}
$trendsPreflight = Get-LocalPostgresPreflight -Configuration $trendsDatabase -Repository $trendsRepo
$trendsSql = Join-Path $trendsRepo 'src/Roblox.Trends.Infrastructure.Persistence/Migrations/deploy.sql'
$trendsHash = (Get-FileHash -LiteralPath $trendsSql -Algorithm SHA256).Hash
if ([string]::IsNullOrEmpty($ExpectedSqlSha256) -eq $false -and $trendsHash -cne $ExpectedSqlSha256.ToUpperInvariant()) {
    throw 'The migration SQL differs from the reviewed SHA256. Review it again before applying.'
}
$trendsPreflight | Add-Member -NotePropertyName SqlSha256 -NotePropertyValue $trendsHash
$trendsPreflight | Add-Member -NotePropertyName MigrationApplied -NotePropertyValue $false
$trendsPreflight
if ($trendsPreflight.SchemaReady) {
    Write-Output 'The local schema already matches this checkout. No migration was executed.'
    return
}
if ($WhatIfPreference -eq $false) {
    if ([string]::IsNullOrEmpty($ExpectedSqlSha256) -or [string]::IsNullOrWhiteSpace($BackupPath)) {
        throw 'An actual apply requires the reviewed ExpectedSqlSha256 and an existing verified custom-format BackupPath. Preview with -WhatIf.'
    }
    $trendsBackupRoot = [IO.Path]::GetFullPath((Join-Path $trendsRepo 'artifacts/schema-rollout')) + [IO.Path]::DirectorySeparatorChar
    $trendsBackup = [IO.Path]::GetFullPath($BackupPath)
    if ($trendsBackup.StartsWith($trendsBackupRoot, [StringComparison]::OrdinalIgnoreCase) -eq $false -or
        (Test-Path -LiteralPath $trendsBackup -PathType Leaf) -eq $false) {
        throw 'BackupPath must be an existing file inside the ignored artifacts/schema-rollout directory.'
    }
    $trendsArchive = [IO.File]::OpenRead($trendsBackup)
    try {
        $trendsMagic = [byte[]]::new(5)
        if ($trendsArchive.Read($trendsMagic, 0, 5) -ne 5 -or [Text.Encoding]::ASCII.GetString($trendsMagic) -cne 'PGDMP') {
            throw 'BackupPath is not a PostgreSQL custom-format archive.'
        }
    } finally { $trendsArchive.Dispose() }
    # Archive readability and a restored disposable copy must be checked before approving this entry point.
    Write-Output ([pscustomobject]@{ BackupSha256 = (Get-FileHash -LiteralPath $trendsBackup -Algorithm SHA256).Hash })
}
if ($PSCmdlet.ShouldProcess("$ExpectedDatabase at $($trendsDatabase.Host):$ExpectedPort as $ExpectedUsername", 'Apply reviewed forward EF migrations')) {
    # Recheck the file immediately before execution. EF SQL owns its per-migration transactions.
    if ((Get-FileHash -LiteralPath $trendsSql -Algorithm SHA256).Hash -cne $trendsHash) {
        throw 'The SQL file changed after preflight; no migration was executed.'
    }
    [void](Invoke-LocalPostgres -Configuration $trendsDatabase -SqlFile $trendsSql -AllowWrites)
    $trendsAfter = Get-LocalPostgresPreflight -Configuration $trendsDatabase -Repository $trendsRepo
    if ($trendsAfter.SchemaReady -eq $false) {
        throw 'SQL completed but the schema manifest does not match this checkout. No successful rollout is reported.'
    }
    Write-Output 'Forward migration SQL completed and the exact source migration manifest is present. Complete the documented data/readiness checks before starting writers.'
}
