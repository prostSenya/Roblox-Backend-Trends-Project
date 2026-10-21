#requires -Version 7.0
# Shared by local launch/migration entry points. Never write the resolved credentials.

function Get-LocalPostgresConfiguration {
    param([Parameter(Mandatory)][string]$Repository)

    $connection = $env:ConnectionStrings__Trends
    $source = 'environment'
    $state = $null
    $stateFile = Join-Path $env:LOCALAPPDATA 'RobloxTrends/dev-state.json'
    if ([string]::IsNullOrWhiteSpace($connection)) {
        [xml]$project = Get-Content -LiteralPath (Join-Path $Repository 'RobloxTrendsWebApi/RobloxTrendsWebApi.csproj') -Raw
        $secretsId = [string]$project.SelectSingleNode('/Project/PropertyGroup/UserSecretsId').InnerText
        if ($secretsId -notmatch '^[a-zA-Z0-9_.-]+$') {
            throw 'The API project must declare one safe UserSecretsId.'
        }
        $secretsFile = Join-Path $env:APPDATA "Microsoft/UserSecrets/$secretsId/secrets.json"
        if (Test-Path -LiteralPath $secretsFile -PathType Leaf) {
            try {
                $secrets = Get-Content -LiteralPath $secretsFile -Raw | ConvertFrom-Json
                $property = $secrets.PSObject.Properties['ConnectionStrings:Trends']
                if ($null -ne $property) { $connection = [string]$property.Value }
            } catch { throw 'The local User Secrets file is invalid; its contents were not logged.' }
            $source = 'project User Secrets'
        }
    }
    if ([string]::IsNullOrWhiteSpace($connection) -and (Test-Path -LiteralPath $stateFile -PathType Leaf)) {
        try { $state = Get-Content -LiteralPath $stateFile -Raw | ConvertFrom-Json }
        catch { throw 'The local PostgreSQL state file is invalid; its contents were not logged.' }
        $connection = [string]$state.ConnectionString
        $source = 'legacy dev-state'
    }
    if ([string]::IsNullOrWhiteSpace($connection)) {
        throw 'No PostgreSQL connection was found in environment, project User Secrets or legacy dev-state.'
    }

    $builder = [System.Data.Common.DbConnectionStringBuilder]::new()
    try { $builder.set_ConnectionString($connection) }
    catch { throw 'The PostgreSQL connection string is invalid; its contents were not logged.' }
    $values = @{}
    foreach ($entry in @{
        Host = @('Host', 'Server'); Port = @('Port'); Database = @('Database', 'Initial Catalog')
        Username = @('Username', 'User ID', 'UserId', 'User Name', 'UID'); Password = @('Password', 'PWD')
    }.GetEnumerator()) {
        foreach ($alias in $entry.Value) {
            if ($builder.ContainsKey($alias)) {
                if ($values.ContainsKey($entry.Key)) { throw 'Ambiguous PostgreSQL connection aliases are not supported.' }
                $values[$entry.Key] = [string]$builder.get_Item($alias)
            }
        }
    }
    $port = 5432
    if ($values.ContainsKey('Port') -and [int]::TryParse($values.Port, [ref]$port) -eq $false) {
        throw 'The local PostgreSQL port is invalid.'
    }
    if ($values.Host -notin @('127.0.0.1', 'localhost', '::1') -or $port -lt 1 -or $port -gt 65535 -or
        $values.Database -notmatch '^[a-zA-Z_][a-zA-Z0-9_]{0,62}$' -or
        $values.Username -notmatch '^[a-zA-Z_][a-zA-Z0-9_]{0,62}$') {
        throw 'Local scripts require one loopback host, valid port and explicit simple database/user names.'
    }

    $binaryDirectory = Join-Path $env:ProgramFiles 'PostgreSQL/18/bin'
    if ($null -ne $state -and [string]::IsNullOrWhiteSpace([string]$state.BinaryDirectory) -eq $false) {
        $binaryDirectory = [string]$state.BinaryDirectory
    }
    $psql = Join-Path $binaryDirectory 'psql.exe'
    if ((Test-Path -LiteralPath $psql -PathType Leaf) -eq $false) {
        $command = Get-Command psql -ErrorAction SilentlyContinue
        if ($null -eq $command) { throw 'Install PostgreSQL client tools or configure BinaryDirectory in local dev-state.' }
        $psql = $command.Source
    }
    $password = [Security.SecureString]::new()
    if ([string]::IsNullOrEmpty([string]$values.Password) -eq $false) {
        $password = ConvertTo-SecureString ([string]$values.Password) -AsPlainText -Force
    }
    [pscustomobject]@{
        Host = $values.Host; Port = $port; Database = $values.Database; Username = $values.Username
        Source = $source; PsqlPath = $psql
        Connection = ConvertTo-SecureString $connection -AsPlainText -Force
        Password = $password
    }
}

function Invoke-LocalPostgres {
    param(
        [Parameter(Mandatory)]$Configuration,
        [string]$Sql,
        [string]$SqlFile,
        [switch]$AllowWrites
    )

    $start = [Diagnostics.ProcessStartInfo]::new($Configuration.PsqlPath)
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $start.RedirectStandardInput = $true
    foreach ($argument in @('-X', '-w', '-q', '-A', '-t', '-h', $Configuration.Host, '-p', [string]$Configuration.Port,
        '-U', $Configuration.Username, '-d', $Configuration.Database, '-v', 'ON_ERROR_STOP=1')) {
        $start.ArgumentList.Add($argument)
    }
    if ([string]::IsNullOrEmpty($SqlFile) -eq $false) {
        $start.ArgumentList.Add('-f')
        $start.ArgumentList.Add($SqlFile)
    }
    $password = [System.Net.NetworkCredential]::new('', $Configuration.Password).Password
    $start.Environment['PGPASSWORD'] = $password
    $start.Environment['PGAPPNAME'] = 'RobloxTrendsLocalPreflight'
    $start.Environment['PGCONNECT_TIMEOUT'] = '5'
    $start.Environment['PGOPTIONS'] = if ($AllowWrites) {
        '-c lock_timeout=10000 -c statement_timeout=120000'
    } else { '-c default_transaction_read_only=on -c statement_timeout=10000' }
    $process = [Diagnostics.Process]::new()
    $process.StartInfo = $start
    try {
        [void]$process.Start()
        $outputTask = $process.StandardOutput.ReadToEndAsync()
        $errorTask = $process.StandardError.ReadToEndAsync()
        if ([string]::IsNullOrEmpty($SqlFile)) { $process.StandardInput.WriteLine($Sql) }
        $process.StandardInput.Close()
        # Server-side statement/lock limits govern execution. Never restart PostgreSQL on a client timeout.
        $process.WaitForExit()
        $output = $outputTask.GetAwaiter().GetResult()
        [void]$errorTask.GetAwaiter().GetResult()
        if ($process.ExitCode -ne 0) {
            throw 'PostgreSQL command failed. No successful completion is reported; inspect schema history before retrying. Server details were not logged.'
        }
        return $output.Trim()
    } finally {
        $start.Environment.Remove('PGPASSWORD') | Out-Null
        $password = $null
        $process.Dispose()
    }
}

function Get-LocalPostgresPreflight {
    param([Parameter(Mandatory)]$Configuration, [Parameter(Mandatory)][string]$Repository)

    $identitySql = @'
BEGIN READ ONLY;
SELECT json_build_object('database',current_database(),'user',current_user,'port',inet_server_port(),'serverAddress',host(inet_server_addr()),
 'readOnly',current_setting('transaction_read_only'),
 'hasHistory',to_regclass('public."__EFMigrationsHistory"') IS NOT NULL,
 'publicTables',(SELECT count(*) FROM pg_tables WHERE schemaname='public'));
COMMIT;
'@
    $identity = Invoke-LocalPostgres -Configuration $Configuration -Sql $identitySql | ConvertFrom-Json
    if ($identity.database -cne $Configuration.Database -or $identity.user -cne $Configuration.Username -or
        $identity.port -ne $Configuration.Port -or $identity.serverAddress -notin @('127.0.0.1', '::1') -or $identity.readOnly -ne 'on') {
        throw 'The PostgreSQL server identity does not match the resolved local configuration.'
    }
    $applied = @()
    if ($identity.hasHistory) {
        $historySql = 'SELECT COALESCE(json_agg("MigrationId" ORDER BY "MigrationId"),''[]''::json) FROM public."__EFMigrationsHistory";'
        $applied = @(Invoke-LocalPostgres -Configuration $Configuration -Sql $historySql | ConvertFrom-Json)
    } elseif ($identity.publicTables -ne 0) {
        throw 'The target contains unmanaged public tables; refusing to infer a migration baseline.'
    }
    $migrationDirectory = Join-Path $Repository 'src/Roblox.Trends.Infrastructure.Persistence/Migrations'
    $expected = @(Get-ChildItem -LiteralPath $migrationDirectory -Filter '*.cs' -File |
        Where-Object { $_.BaseName -match '^\d{14}_[^.]+$' } | Sort-Object BaseName | ForEach-Object { $_.BaseName })
    if ($expected.Count -eq 0 -or $applied.Count -gt $expected.Count) {
        throw 'The source migration manifest is empty or the target schema is newer than this checkout.'
    }
    for ($index = 0; $index -lt $applied.Count; $index++) {
        if ($applied[$index] -cne $expected[$index]) {
            throw 'The target migration history is not an exact prefix of this checkout; manual review is required.'
        }
    }
    [pscustomobject]@{
        Database = $identity.database; Username = $identity.user; Port = $identity.port
        ConfigurationSource = $Configuration.Source; ReadOnly = $true
        AppliedCount = $applied.Count; ExpectedCount = $expected.Count
        SchemaReady = $applied.Count -eq $expected.Count
        PendingMigrations = @($expected | Select-Object -Skip $applied.Count)
    }
}
